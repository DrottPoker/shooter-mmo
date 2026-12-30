using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Mmorpg.Client.Editor;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Ui;
using Mmorpg.Client.WorldActors;
using Mmorpg.Client.Worlds;
using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Worlds;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Tests.EditMode
{
    // The presentation of a change of place on Development World 2's places: the presenter's
    // place, cover, pointer capture, and camera, the black cover image, the menu of an opening,
    // and the orbit camera's turn and collision switch. The Editor sends no Unity messages outside
    // Play Mode, so the tests send them.
    public sealed class PlaceTransitionPresentationTests
    {
        private const string LocalPlayerPrefabPath = "Assets/Prefabs/Player/LocalPlayer.prefab";
        private const string TransitionId = DevelopmentWorld2Builder.CellarTransitionId;

        private const string StairTransitionId = "keep-cellar-stair";

        // The curb around a StairDown of the underground kit, 0.3 m wide and 0.5 m high.
        private const float WellCurb = 0.3f;
        private const float WellCurbHeight = 0.5f;

        private static readonly Vector3 OnTheSurface = new Vector3(-16.6f, 0f, 19.4f);
        private static readonly Vector3 InTheCellar = new Vector3(3f, 0f, 1011f);

        // The click areas the world builder names: the keep's cellar stair with its curbs and the
        // dark it ends in, each whole stair up with its black panels, and the stair down with its
        // curbs and black sides.
        private static readonly Bounds KeepStairArea = Area(-17.9f, -2.5f, 20.2f, -15.6f, 0.6f, 23.7f);
        private static readonly Bounds CellarStairArea = Area(1.6f, 0f, 1014f, 4.4f, 4.8f, 1018f);
        private static readonly Bounds StairwellArea = Area(18f, -3f, 1002f, 20f, 0.6f, 1006.2f);
        private static readonly Bounds LowerCellarStairArea = Area(1.6f, 0f, 1232f, 4.4f, 4.8f, 1236f);

        // A one-way drop that AddOneWayDrop adds: from a ladder down on the surface, whose volume is
        // also its click area, to an arrival-only end in the upper cellar beside InTheCellar.
        private const string DropTransitionId = "test-one-way-drop";
        private static readonly Bounds DropLadderArea = Area(39f, -1f, 39f, 41f, 2f, 41f);
        private static readonly Vector3 DropLanding = new Vector3(6f, 0f, 1010f);

        // Where the drop's arrival-only end may show its opening: a box in the cellar that holds
        // no volume and no other opening.
        private static readonly Bounds DropLandingArea = Area(5.5f, 0f, 1007.5f, 6.5f, 2f, 1008.5f);

        // The openings these tests use, by transition. Openings gives the library's entrances on
        // the surface their openings as the planner gives them from the room maps, and every
        // other end a ladder with its volume as its area.
        private static readonly Dictionary<string, (TransitionOpeningKind Kind, Bounds Area)[]> NamedOpenings =
            new Dictionary<string, (TransitionOpeningKind Kind, Bounds Area)[]>
            {
                [TransitionId] = new[] { (TransitionOpeningKind.StairsDown, KeepStairArea), (TransitionOpeningKind.StairsUp, CellarStairArea) },
                [StairTransitionId] = new[] { (TransitionOpeningKind.StairsDown, StairwellArea), (TransitionOpeningKind.StairsUp, LowerCellarStairArea) }
            };

        private readonly List<Object> objects = new List<Object>();
        private WorldManifestDocument manifest;

        // The opening of every entrance of the library on the surface, by transition and place.
        private Dictionary<(string Transition, string Place), (TransitionOpeningKind Kind, Bounds Area)> entranceOpenings;
        private List<TransitionOpeningKind> openingKinds;
        private List<Bounds> openingAreas;
        private WorldPlacesAuthoring places;
        private LocalPlayerSource localPlayers;
        private LocalPlayerController player;
        private WorldInputFocus inputFocus;
        private PlaceTransitionPresenter presenter;
        private int placeChanges;

        [SetUp]
        public void SetUp()
        {
            manifest = DevelopmentWorldBuilder.LoadManifest(DevelopmentWorld2Builder.WorldId);
            places = Create<WorldPlacesAuthoring>("Places");

            Assert.That(NamedOpenings.Keys, Is.SubsetOf(manifest.transitions.Select(transition => transition.id)));
            entranceOpenings = UndergroundRoomSync.Plan(UndergroundRoomBuilder.WorldDirectory(manifest.worldId), manifest).Transitions
                .SelectMany(transition => transition.Ends.Where(end => end.Entrance != null).Select(end => (transition.Id, end)))
                .ToDictionary(entry => (entry.Id, entry.end.PlaceId), entry => (entry.end.Entrance.OpeningKind, entry.end.Entrance.Area));
            Assert.That(entranceOpenings, Is.Not.Empty);
            (openingKinds, openingAreas) = Openings(manifest.transitions);
            places.Configure(manifest.places, manifest.transitions, openingKinds.ToArray(), openingAreas.ToArray());
            Assert.That(places.TryValidate(out var error), Is.True, error);

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(LocalPlayerPrefabPath);
            var instance = Object.Instantiate(prefab);
            objects.Add(instance);
            player = instance.GetComponent<LocalPlayerController>();
            player.transform.position = OnTheSurface;
            localPlayers = new LocalPlayerSource();
            localPlayers.Set(player);

            inputFocus = new WorldInputFocus();
            presenter = Create<PlaceTransitionPresenter>("PlaceTransitionPresenter");
            presenter.Initialize(places, localPlayers, null, inputFocus);
            Send(presenter, "OnEnable");
            placeChanges = 0;
            presenter.PlaceChanged += () => placeChanges++;
        }

        [TearDown]
        public void TearDown()
        {
            Send(presenter, "OnDisable");
            foreach (var value in objects)
            {
                if (value != null)
                {
                    Object.DestroyImmediate(value);
                }
            }

            objects.Clear();
        }

        [Test]
        public void ThePresenterTakesTheFirstPlaceAndCoversAChangeOfPlace()
        {
            var orbit = player.PlayerCamera;
            Assert.That(orbit, Is.Not.Null);
            Assert.That(presenter.PlaceIndex, Is.EqualTo(-1), "before its first frame");

            Send(presenter, "LateUpdate");
            Assert.That(placeChanges, Is.EqualTo(1));
            Assert.That(presenter.PlaceIndex, Is.EqualTo(PlaceIndex("surface")));
            Assert.That(presenter.PlaceKind, Is.EqualTo(WorldPlaceKinds.Surface));
            Assert.That(presenter.IsUnderground, Is.False);
            Assert.That(presenter.CoverAlpha, Is.Zero);
            Assert.That(orbit.CollisionEnabled, Is.True);
            Assert.That(inputFocus.IsPointerOverInterface(Vector2.zero), Is.False);

            player.transform.position = InTheCellar;
            Send(presenter, "LateUpdate");
            Assert.That(placeChanges, Is.EqualTo(2));
            Assert.That(presenter.PlaceIndex, Is.EqualTo(PlaceIndex(DevelopmentWorld2Builder.CellarPlaceId)));
            Assert.That(presenter.PlaceKind, Is.EqualTo(WorldPlaceKinds.Underground));
            Assert.That(presenter.IsUnderground, Is.True);
            Assert.That(presenter.CoverAlpha, Is.EqualTo(1f));
            Assert.That(presenter.IsCovered, Is.True);
            Assert.That(orbit.CollisionEnabled, Is.False, "the camera passes the cellar's walls");
            Assert.That(inputFocus.IsPointerOverInterface(Vector2.zero), Is.True, "the cover holds the pointer");

            player.transform.position = OnTheSurface;
            Send(presenter, "LateUpdate");
            Assert.That(placeChanges, Is.EqualTo(3));
            Assert.That(presenter.IsUnderground, Is.False);
            Assert.That(orbit.CollisionEnabled, Is.True);
        }

        // The message turns the camera by the difference of the two ends' directions.
        [Test]
        public void TheMessageCoversAndTurnsTheCamera()
        {
            var transition = places.Transition(places.TransitionIndex(TransitionId));
            transition.ends[1].arrival.yawDegrees = 90f;
            var orbit = player.PlayerCamera;
            Send(presenter, "LateUpdate");
            orbit.RotateYaw(30f);
            var before = orbit.Yaw;

            presenter.GetType()
                .GetMethod("OnOwnerPlaceTransitionReceived", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(presenter, new object[] { new RealtimeOwnerPlaceTransition(TransitionId, 1, 10) });
            Assert.That(orbit.Yaw, Is.EqualTo(before), "the handler only notes the message");
            Send(presenter, "LateUpdate");

            var expected = PlaceTransitionPresenter.TurnDegrees(90f, transition.ends[0].arrival.yawDegrees);
            // From the test's yaw 90 to the keep's arrival, yaw 180, facing away from the stair.
            Assert.That(expected, Is.EqualTo(90f).Within(0.001f));
            Assert.That(Mathf.DeltaAngle(before + expected, orbit.Yaw), Is.EqualTo(0f).Within(0.001f));
            Assert.That(presenter.CoverAlpha, Is.EqualTo(1f));

            // A transition the scene does not know covers without a turn.
            var turned = orbit.Yaw;
            presenter.GetType()
                .GetMethod("OnOwnerPlaceTransitionReceived", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(presenter, new object[] { new RealtimeOwnerPlaceTransition("unknown", 0, 11) });
            Send(presenter, "LateUpdate");
            Assert.That(orbit.Yaw, Is.EqualTo(turned));
        }

        // A scene without places, or a presenter without a player, does nothing.
        [Test]
        public void WithoutPlacesOrAPlayerNothingCovers()
        {
            presenter.Initialize(null, localPlayers, null, inputFocus);
            player.transform.position = InTheCellar;
            Send(presenter, "LateUpdate");
            Assert.That(placeChanges, Is.Zero);
            Assert.That(presenter.IsUnderground, Is.False);
            Assert.That(presenter.PlaceKind, Is.EqualTo(WorldPlaceKinds.Surface));

            presenter.Initialize(places, new LocalPlayerSource(), null, inputFocus);
            Send(presenter, "LateUpdate");
            Assert.That(placeChanges, Is.Zero);
            Assert.That(presenter.PlaceIndex, Is.EqualTo(-1));
            Assert.That(presenter.CoverAlpha, Is.Zero);
        }

        [Test]
        public void TheCoverIsOneBlackImageInItsLayerThatTakesNoPointer()
        {
            var cover = Create<WorldCover>("WorldCover");
            cover.Initialize(presenter);
            cover.Refresh();

            Assert.That(cover.Canvas, Is.Not.Null);
            Assert.That(cover.Canvas.name, Is.EqualTo(WorldCover.CanvasName));
            Assert.That(cover.Canvas.sortingOrder, Is.EqualTo(UiLayers.SortingOrder(UiLayer.WorldCover)));
            Assert.That(cover.Canvas.renderMode, Is.EqualTo(RenderMode.ScreenSpaceOverlay));
            Assert.That(cover.Canvas.GetComponentsInChildren<GraphicRaycaster>(true), Is.Empty);
            var images = cover.Canvas.GetComponentsInChildren<Image>(true);
            Assert.That(images, Has.Length.EqualTo(1));
            Assert.That(images[0].raycastTarget, Is.False);
            Assert.That(images[0].rectTransform.anchorMin, Is.EqualTo(Vector2.zero));
            Assert.That(images[0].rectTransform.anchorMax, Is.EqualTo(Vector2.one));
            Assert.That(cover.IsShown, Is.False, "inactive while the World shows");
            Assert.That(cover.Alpha, Is.Zero);

            Send(presenter, "LateUpdate");
            player.transform.position = InTheCellar;
            Send(presenter, "LateUpdate");
            cover.Refresh();
            Assert.That(cover.IsShown, Is.True);
            Assert.That(cover.Alpha, Is.EqualTo(1f));
            Assert.That(images[0].color, Is.EqualTo(new Color(0f, 0f, 0f, 1f)));
        }

        // The orbit camera turns by whole degrees around the player and wraps, and its collision
        // switch starts on.
        [Test]
        public void TheOrbitCameraTurnsAndSwitchesItsCollision()
        {
            var cameraObject = new GameObject("OrbitCameraTest", typeof(Camera));
            objects.Add(cameraObject);
            var orbit = cameraObject.AddComponent<OrbitCameraController>();

            Assert.That(orbit.CollisionEnabled, Is.True);
            orbit.RotateYaw(-90f);
            Assert.That(orbit.Yaw, Is.EqualTo(270f).Within(0.001f));
            Assert.That(orbit.Pitch, Is.EqualTo(40f), "the pose was set up");
            orbit.RotateYaw(450f);
            Assert.That(orbit.Yaw, Is.EqualTo(0f).Within(0.001f));
            orbit.CollisionEnabled = false;
            Assert.That(orbit.CollisionEnabled, Is.False);
        }

        // An opening's options: the way through comes first, so a left click takes it, and Examine
        // describes it. Nothing beside the opening, nothing while the cover shows.
        [Test]
        public void TheMenuOffersTheWayThroughAnOpeningAndExamine()
        {
            var texts = FixtureTexts.Ui();
            var messages = new GameMessageLog();
            var menu = Create<PlaceTransitionMenu>("PlaceTransitionMenu");
            menu.Initialize(places, presenter, null, localPlayers, messages, texts);
            var builder = new WorldMenuBuilder();
            var transition = places.TransitionIndex(TransitionId);
            var entry = places.Volume(transition, 0);
            var stair = places.Volume(transition, 1);

            // The keep's cellar stair: its fifth step, below the floor of the keep's east room.
            var keepStep = new Vector3((entry.minimumX + entry.maximumX) * 0.5f, -1.65f, entry.minimumZ + 0.25f);
            builder.Begin(default(Ray), null);
            menu.AddOptionsAt(builder, keepStep);
            builder.Add(WorldMenuOption.ForWalk(menu, 99, "Walk here", default(Ray)));
            builder.Finish();
            Assert.That(builder.Options.Count, Is.EqualTo(3));
            Assert.That(builder.Default.Label, Is.EqualTo("Climb down the stairs"));
            Assert.That(builder.Options[1].Label, Is.EqualTo("Walk here"));
            var examine = builder.Options[2];
            Assert.That(examine.IsPassive, Is.True);
            Assert.That(examine.Label, Is.EqualTo("Examine"));
            Assert.That(menu.ExecuteWorldMenuOption(examine), Is.True);
            Assert.That(messages.Messages[messages.Messages.Count - 1].Text,
                Is.EqualTo("Stairs that lead down into the dark."));

            // The stair's opening: its top treads, found from the ground under the pointer.
            builder.Begin(default(Ray), null);
            menu.AddOptionsAt(builder, new Vector3((stair.minimumX + stair.maximumX) * 0.5f, stair.minimumY + 0.2f, stair.maximumZ - 0.2f));
            builder.Finish();
            Assert.That(builder.Default.Label, Is.EqualTo("Climb up the stairs"));
            Assert.That(builder.Options[1].Argument, Is.EqualTo("Stairs that lead up into the dark."));

            // The stair down in the upper cellar: its lowest steps below the floor.
            var stairwell = places.Volume(places.TransitionIndex(StairTransitionId), 0);
            builder.Begin(default(Ray), null);
            menu.AddOptionsAt(builder, new Vector3((stairwell.minimumX + stairwell.maximumX) * 0.5f, -1.65f, stairwell.maximumZ - 0.25f));
            builder.Finish();
            Assert.That(builder.Default.Label, Is.EqualTo("Climb down the stairs"));
            Assert.That(builder.Options[1].Argument, Is.EqualTo("Stairs that lead down into the dark."));

            // Nothing beside an opening.
            builder.Begin(default(Ray), null);
            menu.AddOptionsAt(builder, OnTheSurface + new Vector3(10f, 0f, 0f));
            Assert.That(builder.Options, Is.Empty);

            // While the cover shows, the opening offers nothing and runs nothing.
            Send(presenter, "LateUpdate");
            player.transform.position = InTheCellar;
            Send(presenter, "LateUpdate");
            Assert.That(presenter.IsCovered, Is.True);
            builder.Begin(default(Ray), null);
            menu.AddOptionsAt(builder, keepStep);
            Assert.That(builder.Options, Is.Empty);
            var count = messages.Messages.Count;
            Assert.That(menu.ExecuteWorldMenuOption(examine), Is.False);
            Assert.That(messages.Messages.Count, Is.EqualTo(count));
        }

        // An opening is found from every ground point that the pointer's ray can end on in its
        // click area, and not from the floor beside it.
        [Test]
        public void AnOpeningIsFoundInItsClickArea()
        {
            var entryTransition = places.TransitionIndex(TransitionId);
            var stairTransition = places.TransitionIndex(StairTransitionId);
            var rise = DevelopmentWorld2Builder.CellarStairRise;
            var tread = DevelopmentWorld2Builder.CellarStairTread;

            // The keep's cellar stair: each of its six steps, which descend toward +Z, its sill,
            // the tops of the curb on its west side and at its far end, not the floor 0.3 m outside
            // them or in front of the sill.
            var keepWell = DevelopmentWorld2Builder.KeepCellarWell;
            var lining = DevelopmentWorld2Builder.KeepCellarLining;
            for (var step = 0; step < DevelopmentWorld2Builder.KeepCellarSteps; step++)
            {
                AssertFound(
                    new Vector3(keepWell.center.x, -rise * (step + 1), keepWell.yMin + (tread * (step + 0.5f))),
                    entryTransition,
                    0);
            }

            AssertFound(new Vector3(keepWell.center.x, 0f, keepWell.yMin - (DevelopmentWorld2Builder.KeepCellarSill * 0.5f)), entryTransition, 0);
            AssertFound(new Vector3(keepWell.xMin - (lining * 0.5f), DevelopmentWorld2Builder.KeepCellarCurbHeight, keepWell.center.y), entryTransition, 0);
            AssertFound(new Vector3(keepWell.center.x, DevelopmentWorld2Builder.KeepCellarCurbHeight, keepWell.yMax + (lining * 0.5f)), entryTransition, 0);
            AssertNotFound(new Vector3(keepWell.xMin - lining - 0.3f, 0f, keepWell.center.y));
            AssertNotFound(new Vector3(keepWell.center.x, 0f, keepWell.yMax + lining + 0.3f));
            AssertNotFound(new Vector3(keepWell.center.x, 0f, keepWell.yMin - DevelopmentWorld2Builder.KeepCellarSill - 0.3f));

            // Each stair up of an underground room, which rises toward +Z to its volume's far
            // edge: its first step, its top step, and the black panel it ends in, not the floor
            // 0.3 m in front of it.
            var upRise = UndergroundRoomBuilder.StairUpRise;
            var upTread = UndergroundRoomBuilder.StairUpTread;
            var stairs = new[] { (entryTransition, 1), (stairTransition, 1) };
            foreach (var (stairOf, end) in stairs)
            {
                var volume = places.Volume(stairOf, end);
                var x = (volume.minimumX + volume.maximumX) * 0.5f;
                var top = volume.maximumZ;
                var foot = top - UndergroundRoomBuilder.StairUpLength;
                AssertFound(new Vector3(x, upRise, foot + (upTread * 0.5f)), stairOf, end);
                AssertFound(new Vector3(x, UndergroundRoomBuilder.StairUpSteps * upRise, top - (upTread * 0.5f)), stairOf, end);
                AssertFound(new Vector3(x, 4f, top), stairOf, end);
                AssertNotFound(new Vector3(x, 0f, foot - 0.3f));
            }

            // The stair down in the upper cellar, which descends toward -Z from the well's north
            // end to its volume's south edge: each of its eight steps, a curb's top, and a black
            // side just below the floor, not the floor 0.3 m outside a curb.
            var downVolume = places.Volume(stairTransition, 0);
            var well = Rect.MinMaxRect(
                downVolume.minimumX,
                downVolume.minimumZ,
                downVolume.maximumX,
                downVolume.minimumZ + UndergroundRoomBuilder.StairDownWellLength);
            var downTread = UndergroundRoomBuilder.StairDownTread;
            for (var step = 0; step < UndergroundRoomBuilder.StairDownSteps; step++)
            {
                AssertFound(
                    new Vector3(well.center.x, -UndergroundRoomBuilder.StairDownRise * (step + 1), well.yMax - (downTread * (step + 0.5f))),
                    stairTransition,
                    0);
            }

            AssertFound(new Vector3(well.xMin - (WellCurb * 0.5f), WellCurbHeight, well.center.y), stairTransition, 0);
            AssertFound(new Vector3(well.center.x, WellCurbHeight, well.yMin - (WellCurb * 0.5f)), stairTransition, 0);
            AssertFound(new Vector3(well.xMin, -0.6f, well.center.y), stairTransition, 0);
            AssertFound(new Vector3(well.center.x, -0.6f, well.yMax), stairTransition, 0);
            AssertNotFound(new Vector3(well.xMin - WellCurb - 0.3f, 0f, well.center.y));
            AssertNotFound(new Vector3(well.center.x, 0f, well.yMin - WellCurb - 0.3f));

            // A point on a face, or just beyond it, counts; farther beyond it does not.
            AssertFound(new Vector3(StairwellArea.min.x - (PlaceTransitionMenu.AreaTolerance * 0.5f), 0f, well.center.y), stairTransition, 0);
            AssertNotFound(new Vector3(StairwellArea.min.x - (PlaceTransitionMenu.AreaTolerance * 2f), 0f, well.center.y));
            Assert.That(PlaceTransitionMenu.TryFindOpening(null, new Vector3(well.center.x, -UndergroundRoomBuilder.StairDownRise, well.center.y), out _, out _), Is.False);
        }

        // The openings of the library's entrances on the surface: each holds the floor of its
        // end's volume, with its way through, and not the floor 0.5 m outside its area.
        [Test]
        public void TheSurfaceEntrancesOfferTheirWaysThrough()
        {
            var texts = FixtureTexts.Ui();
            var menu = Create<PlaceTransitionMenu>("PlaceTransitionMenu");
            menu.Initialize(places, presenter, null, localPlayers, new GameMessageLog(), texts);
            var openings = new List<(int Transition, int End, string Label, Bounds Area)>();
            foreach (var entry in entranceOpenings)
            {
                var transition = places.TransitionIndex(entry.Key.Transition);
                var end = System.Array.FindIndex(places.Transition(transition).ends, candidate => candidate.placeId == entry.Key.Place);
                if (places.CanBeEntered(transition, end))
                {
                    openings.Add((transition, end, PlaceTransitionMenu.OptionText(entry.Value.Kind, texts), entry.Value.Area));
                }
            }

            Assert.That(openings, Is.Not.Empty);
            foreach (var (transition, end, label, area) in openings)
            {
                var volume = places.Volume(transition, end);
                var floor = new Vector3(
                    (volume.minimumX + volume.maximumX) * 0.5f,
                    volume.minimumY + 0.2f,
                    (volume.minimumZ + volume.maximumZ) * 0.5f);
                AssertFound(floor, transition, end);

                var builder = new WorldMenuBuilder();
                builder.Begin(default(Ray), null);
                menu.AddOptionsAt(builder, floor);
                builder.Finish();
                Assert.That(builder.Default.Label, Is.EqualTo(label));
                AssertNotFound(new Vector3(area.max.x + 0.5f, floor.y, area.max.z + 0.5f));
            }
        }

        // An arrival-only end needs no opening. An opening it has needs a click area of positive
        // size, anywhere, since the end has no volume to hold; an end without one has no area. An
        // end that can be entered still needs its opening.
        [Test]
        public void AnArrivalOnlyEndNeedsNoOpeningAndAnOpeningItHasNeedsSize()
        {
            AddOneWayDrop(TransitionOpeningKind.None, default(Bounds));
            Assert.That(places.TryValidate(out var error), Is.True, error);
            Assert.That(places.CanBeEntered(places.TransitionIndex(DropTransitionId), 0), Is.True);
            Assert.That(places.CanBeEntered(places.TransitionIndex(DropTransitionId), 1), Is.False);

            AddOneWayDrop(TransitionOpeningKind.StairsUp, DropLandingArea);
            Assert.That(places.TryValidate(out error), Is.True, error);

            AddOneWayDrop(TransitionOpeningKind.StairsUp, default(Bounds));
            Assert.That(places.TryValidate(out error), Is.False);
            Assert.That(error, Does.Contain("opening area without size"));

            AddOneWayDrop(TransitionOpeningKind.None, DropLandingArea);
            Assert.That(places.TryValidate(out error), Is.False);
            Assert.That(error, Does.Contain("arrival only without an opening"));

            var drop = AddOneWayDrop(TransitionOpeningKind.None, default(Bounds));
            drop.ends[1].arrivalOnly = false;
            Assert.That(places.TryValidate(out error), Is.False);
            Assert.That(error, Does.Contain("has no opening kind"));
        }

        // The fallback openings of SetUp leave every arrival-only end without an opening of its
        // own, so a World with two more of them still validates. An arrival-only end at an
        // entrance of the library keeps the entrance's opening, its closed look.
        [Test]
        public void TheFallbackOpeningsLeaveEveryArrivalOnlyEndWithoutAnOpening()
        {
            var transitions = manifest.transitions.Concat(TwoOneWayDrops()).ToArray();
            var (kinds, areas) = Openings(transitions);
            var oneWay = Create<WorldPlacesAuthoring>("OneWayPlaces");
            oneWay.Configure(manifest.places, transitions, kinds.ToArray(), areas.ToArray());

            Assert.That(oneWay.TryValidate(out var error), Is.True, error);
            var fallbacks = 0;
            for (var transition = 0; transition < transitions.Length; transition++)
            {
                for (var end = 0; end < WorldPlaces.TransitionEndCount; end++)
                {
                    var name = transitions[transition].id + " end " + end;
                    if (oneWay.CanBeEntered(transition, end))
                    {
                        continue;
                    }

                    if (entranceOpenings.TryGetValue((transitions[transition].id, transitions[transition].ends[end].placeId), out var entrance))
                    {
                        Assert.That(oneWay.OpeningKind(transition, end), Is.EqualTo(entrance.Kind), name);
                        continue;
                    }

                    fallbacks++;
                    Assert.That(oneWay.OpeningKind(transition, end), Is.EqualTo(TransitionOpeningKind.None), name);
                    Assert.That(oneWay.OpeningArea(transition, end), Is.EqualTo(default(Bounds)), name);
                }
            }

            // The World's own arrival-only ends without an entrance, and the two drops' ends.
            var worldFallbacks = manifest.transitions.Sum(transition => transition.ends.Count(end =>
                !WorldPlaces.CanBeEntered(end) && !entranceOpenings.ContainsKey((transition.id, end.placeId))));
            Assert.That(fallbacks, Is.EqualTo(worldFallbacks + 2));
        }

        // The opening of an arrival-only end offers only Examine, never the way through, and an
        // arrival-only end without an opening is found nowhere, not even at the origin, where its
        // empty click area lies.
        [Test]
        public void TheOpeningOfAnArrivalOnlyEndOffersOnlyExamine()
        {
            var texts = FixtureTexts.Ui();
            var menu = Create<PlaceTransitionMenu>("PlaceTransitionMenu");
            menu.Initialize(places, presenter, null, localPlayers, new GameMessageLog(), texts);
            AddOneWayDrop(TransitionOpeningKind.StairsUp, DropLandingArea);
            var drop = places.TransitionIndex(DropTransitionId);

            var builder = new WorldMenuBuilder();
            builder.Begin(default(Ray), null);
            menu.AddOptionsAt(builder, DropLandingArea.center);
            builder.Finish();
            Assert.That(builder.Options.Count, Is.EqualTo(1));
            Assert.That(builder.Default.IsPassive, Is.True);
            Assert.That(builder.Default.Label, Is.EqualTo("Examine"));
            Assert.That(builder.Default.Argument, Is.EqualTo("Stairs that lead up into the dark."));

            // Its other end goes through as any opening.
            builder.Begin(default(Ray), null);
            menu.AddOptionsAt(builder, DropLadderArea.center);
            builder.Finish();
            Assert.That(builder.Default.Label, Is.EqualTo("Climb down the ladder"));
            AssertFound(DropLadderArea.center, drop, 0);

            AddOneWayDrop(TransitionOpeningKind.None, default(Bounds));
            AssertNotFound(DropLandingArea.center);
            AssertNotFound(Vector3.zero);
            builder.Begin(default(Ray), null);
            menu.AddOptionsAt(builder, Vector3.zero);
            Assert.That(builder.Options, Is.Empty);
        }

        // An arrival-only end holds no position: neither its arrival nor the origin, where its
        // all-zero volume lies, counts as inside a transition end, so the cover never rises
        // there. Arriving at it covers and turns the camera as any arrival does.
        [Test]
        public void AnArrivalOnlyEndHoldsNoPositionAndItsArrivalCoversAndTurns()
        {
            var transition = AddOneWayDrop(TransitionOpeningKind.None, default(Bounds));
            var drop = places.TransitionIndex(DropTransitionId);
            Assert.That(places.TryFindTransitionEnd(Vector3.zero, out _, out _), Is.False);
            Assert.That(places.TryFindTransitionEnd(DropLanding, out _, out _), Is.False);
            Assert.That(places.TryFindTransitionEnd(DropLadderArea.center, out var entered, out var enteredEnd), Is.True);
            Assert.That((entered, enteredEnd), Is.EqualTo((drop, 0)));

            var orbit = player.PlayerCamera;
            Send(presenter, "LateUpdate");
            var before = orbit.Yaw;
            presenter.GetType()
                .GetMethod("OnOwnerPlaceTransitionReceived", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(presenter, new object[] { new RealtimeOwnerPlaceTransition(DropTransitionId, 1, 10) });
            Send(presenter, "LateUpdate");

            var expected = PlaceTransitionPresenter.TurnDegrees(transition.ends[1].arrival.yawDegrees, transition.ends[0].arrival.yawDegrees);
            Assert.That(expected, Is.Not.EqualTo(0f));
            Assert.That(Mathf.DeltaAngle(before + expected, orbit.Yaw), Is.EqualTo(0f).Within(0.001f));
            Assert.That(presenter.CoverAlpha, Is.EqualTo(1f));
        }

        [Test]
        public void TheNearestOpeningNamesTheRoomBehindIt()
        {
            var addresses = manifest.places.Select(place => place.kind == WorldPlaceKinds.Surface ? string.Empty : place.id).ToArray();
            places.Configure(manifest.places, manifest.transitions, openingKinds.ToArray(), openingAreas.ToArray(), null, addresses);
            var surface = PlaceIndex("surface");
            string Behind(int place, Vector3 point, string held = null) => places.RoomBehindOpening(place, point, 30f, held, 10f);
            Vector3 Middle(string transition, int end)
            {
                var volume = places.Volume(places.TransitionIndex(transition), end);
                return new Vector3((volume.minimumX + volume.maximumX) / 2f, volume.minimumY, (volume.minimumZ + volume.maximumZ) / 2f);
            }

            var mouth = Middle("quarry-mine-mouth", 0);
            Assert.That(Behind(surface, mouth), Is.EqualTo("quarry-mine"));
            Assert.That(Behind(surface, mouth + (Vector3.left * 29f)), Is.EqualTo("quarry-mine"));
            Assert.That(Behind(surface, mouth + (Vector3.left * 35f)), Is.Null);
            Assert.That(Behind(surface, mouth + (Vector3.left * 35f), "quarry-mine"), Is.EqualTo("quarry-mine"), "it is kept a little farther");
            Assert.That(Behind(surface, mouth + (Vector3.left * 45f), "quarry-mine"), Is.Null);

            // Between the mine's shaft and the rift's hatch the room that is held stays.
            var between = (Middle("quarry-mine-shaft", 1) + Middle("meadow-rift-shaft", 0)) / 2f;
            Assert.That(Behind(surface, between, "quarry-mine"), Is.EqualTo("quarry-mine"));
            Assert.That(Behind(surface, between, "meadow-rift"), Is.EqualTo("meadow-rift"));

            // A stair down leads to the next room, a way up to the surface to none, and an end that
            // is only arrived at to nothing.
            Assert.That(Behind(PlaceIndex(DevelopmentWorld2Builder.CellarPlaceId), InTheCellar), Is.EqualTo("keep-cellar-lower"));
            Assert.That(Behind(PlaceIndex("quarry-mine"), Middle("quarry-mine-mouth", 1)), Is.Null);
            Assert.That(Behind(-1, mouth), Is.Null);
            var landing = places.Arrival(places.TransitionIndex("town-root-cellar-back-way"), 0);
            Assert.That(places.RoomBehindOpening(surface, new Vector3(landing.x, landing.y, landing.z), 5f, null, 0f), Is.Null);
        }

        [Test]
        public void EveryOpeningKindHasItsTexts()
        {
            var texts = FixtureTexts.Ui();
            foreach (TransitionOpeningKind kind in System.Enum.GetValues(typeof(TransitionOpeningKind)))
            {
                if (kind == TransitionOpeningKind.None)
                {
                    continue;
                }

                Assert.That(PlaceTransitionMenu.OptionText(kind, texts), Is.Not.Empty, kind.ToString());
                Assert.That(PlaceTransitionMenu.ExamineText(kind, texts), Is.Not.Empty, kind.ToString());
            }

            Assert.That(PlaceTransitionMenu.OptionText(TransitionOpeningKind.None, texts), Is.Empty);
        }

        // The opening kind and click area of every end, at index transition * 2 + end: the named
        // openings, the entrances' openings, no opening for an arrival-only end, and a ladder
        // whose area is its volume for every other end.
        private (List<TransitionOpeningKind> Kinds, List<Bounds> Areas) Openings(WorldTransitionDocument[] transitions)
        {
            var kinds = new List<TransitionOpeningKind>();
            var areas = new List<Bounds>();
            foreach (var transition in transitions)
            {
                for (var end = 0; end < transition.ends.Length; end++)
                {
                    if (NamedOpenings.TryGetValue(transition.id, out var openings))
                    {
                        kinds.Add(openings[end].Kind);
                        areas.Add(openings[end].Area);
                    }
                    else if (entranceOpenings.TryGetValue((transition.id, transition.ends[end].placeId), out var entrance))
                    {
                        kinds.Add(entrance.Kind);
                        areas.Add(entrance.Area);
                    }
                    else if (!WorldPlaces.CanBeEntered(transition.ends[end]))
                    {
                        kinds.Add(TransitionOpeningKind.None);
                        areas.Add(default(Bounds));
                    }
                    else
                    {
                        var volume = transition.ends[end].volume;
                        kinds.Add(end == 0 ? TransitionOpeningKind.LadderUp : TransitionOpeningKind.LadderDown);
                        areas.Add(Area(volume.minimumX, volume.minimumY, volume.minimumZ, volume.maximumX, volume.maximumY, volume.maximumZ));
                    }
                }
            }

            return (kinds, areas);
        }

        // Two one-way drops from the surface into the upper cellar, each ending at an arrival-only
        // end without an opening: the first at DropLanding, the second 2 m east of it.
        private static WorldTransitionDocument[] TwoOneWayDrops()
        {
            return new[]
            {
                OneWayDrop(DropTransitionId, DropLadderArea, DropLanding),
                OneWayDrop(DropTransitionId + "-2", Area(43f, -1f, 39f, 45f, 2f, 41f), DropLanding + new Vector3(2f, 0f, 0f))
            };
        }

        // A one-way drop from a ladder on the surface, whose volume is the area given and whose
        // arrival lies 3 m west of its middle, to an arrival-only end in the upper cellar.
        private static WorldTransitionDocument OneWayDrop(string id, Bounds ladder, Vector3 landing)
        {
            return new WorldTransitionDocument
            {
                id = id,
                ends = new[]
                {
                    new WorldTransitionEndDocument
                    {
                        placeId = "surface",
                        volume = new WorldVolumeDocument
                        {
                            minimumX = ladder.min.x,
                            maximumX = ladder.max.x,
                            minimumY = ladder.min.y,
                            maximumY = ladder.max.y,
                            minimumZ = ladder.min.z,
                            maximumZ = ladder.max.z
                        },
                        arrival = new WorldArrivalDocument { x = ladder.center.x - 3f, y = 0f, z = ladder.center.z, yawDegrees = 0f }
                    },
                    new WorldTransitionEndDocument
                    {
                        placeId = DevelopmentWorld2Builder.CellarPlaceId,
                        arrivalOnly = true,
                        arrival = new WorldArrivalDocument { x = landing.x, y = landing.y, z = landing.z, yawDegrees = 90f }
                    }
                }
            };
        }

        // Configures the places with the World's transitions and the one-way drop after them: a
        // ladder down on the surface, and an arrival-only end in the upper cellar at DropLanding
        // with the opening given, or none.
        private WorldTransitionDocument AddOneWayDrop(TransitionOpeningKind landingKind, Bounds landingArea)
        {
            var drop = OneWayDrop(DropTransitionId, DropLadderArea, DropLanding);
            places.Configure(
                manifest.places,
                manifest.transitions.Append(drop).ToArray(),
                openingKinds.Append(TransitionOpeningKind.LadderDown).Append(landingKind).ToArray(),
                openingAreas.Append(DropLadderArea).Append(landingArea).ToArray());
            return drop;
        }

        private static Bounds Area(float minimumX, float minimumY, float minimumZ, float maximumX, float maximumY, float maximumZ)
        {
            var area = new Bounds();
            area.SetMinMax(new Vector3(minimumX, minimumY, minimumZ), new Vector3(maximumX, maximumY, maximumZ));
            return area;
        }

        private void AssertFound(Vector3 point, int transition, int end)
        {
            Assert.That(PlaceTransitionMenu.TryFindOpening(places, point, out var foundTransition, out var foundEnd), Is.True, "at " + point.ToString("F2"));
            Assert.That(foundTransition, Is.EqualTo(transition), "at " + point.ToString("F2"));
            Assert.That(foundEnd, Is.EqualTo(end), "at " + point.ToString("F2"));
        }

        private void AssertNotFound(Vector3 point)
        {
            Assert.That(PlaceTransitionMenu.TryFindOpening(places, point, out _, out _), Is.False, "at " + point.ToString("F2"));
        }

        private int PlaceIndex(string placeId)
        {
            for (var index = 0; index < places.PlaceCount; index++)
            {
                if (places.Place(index).id == placeId)
                {
                    return index;
                }
            }

            Assert.Fail("No place " + placeId);
            return -1;
        }

        private T Create<T>(string name)
            where T : Component
        {
            var gameObject = new GameObject(name);
            objects.Add(gameObject);
            return gameObject.AddComponent<T>();
        }

        // Runs one of the component's Unity messages, which the Editor does not send outside Play
        // Mode.
        private static void Send(Component component, string message)
        {
            component.GetType()
                .GetMethod(message, BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(component, null);
        }
    }
}
