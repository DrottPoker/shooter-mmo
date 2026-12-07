using System.Collections.Generic;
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

        private static readonly Vector3 OnTheSurface = new Vector3(-18.75f, 0f, 22.75f);
        private static readonly Vector3 InTheCellar = new Vector3(1.75f, 0f, 1008.25f);

        private readonly List<Object> objects = new List<Object>();
        private WorldManifestDocument manifest;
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
            places.Configure(
                manifest.places,
                manifest.transitions,
                new[] { TransitionOpeningKind.HatchDown, TransitionOpeningKind.StairsUp });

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
            Assert.That(expected, Is.EqualTo(-90f).Within(0.001f));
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
            var hatch = places.Volume(transition, 0);
            var stair = places.Volume(transition, 1);
            var hatchFloor = new Vector3((hatch.minimumX + hatch.maximumX) * 0.5f, 0f, (hatch.minimumZ + hatch.maximumZ) * 0.5f);

            builder.Begin(default(Ray), null);
            menu.AddOptionsAt(builder, hatchFloor);
            builder.Add(WorldMenuOption.ForWalk(menu, 99, "Walk here", default(Ray)));
            builder.Finish();
            Assert.That(builder.Options.Count, Is.EqualTo(3));
            Assert.That(builder.Default.Label, Is.EqualTo("Climb down the hatch"));
            Assert.That(builder.Options[1].Label, Is.EqualTo("Walk here"));
            var examine = builder.Options[2];
            Assert.That(examine.IsPassive, Is.True);
            Assert.That(examine.Label, Is.EqualTo("Examine"));
            Assert.That(menu.ExecuteWorldMenuOption(examine), Is.True);
            Assert.That(messages.Messages[messages.Messages.Count - 1].Text,
                Is.EqualTo("A hatch in the floor. Steps lead down into the dark."));

            // The stair's opening: its top treads, found from the ground under the pointer.
            builder.Begin(default(Ray), null);
            menu.AddOptionsAt(builder, new Vector3(1.5f, stair.minimumY + 0.2f, stair.maximumZ - 0.2f));
            builder.Finish();
            Assert.That(builder.Default.Label, Is.EqualTo("Climb up the stairs"));
            Assert.That(builder.Options[1].Argument, Is.EqualTo("Stairs that lead up into the dark."));

            // The margin around an opening, and nothing beyond it or below it.
            Assert.That(PlaceTransitionMenu.TryFindOpening(places, hatchFloor + new Vector3(hatch.maximumX - hatchFloor.x + 0.4f, 0f, 0f), out _, out _), Is.True);
            Assert.That(PlaceTransitionMenu.TryFindOpening(places, hatchFloor + new Vector3(hatch.maximumX - hatchFloor.x + 0.6f, 0f, 0f), out _, out _), Is.False);
            Assert.That(PlaceTransitionMenu.TryFindOpening(places, new Vector3(1.5f, stair.minimumY - 0.6f, stair.maximumZ - 0.2f), out _, out _), Is.False);
            Assert.That(PlaceTransitionMenu.TryFindOpening(places, hatchFloor, out var foundTransition, out var foundEnd), Is.True);
            Assert.That(foundTransition, Is.EqualTo(transition));
            Assert.That(foundEnd, Is.Zero);
            builder.Begin(default(Ray), null);
            menu.AddOptionsAt(builder, OnTheSurface + new Vector3(10f, 0f, 0f));
            Assert.That(builder.Options, Is.Empty);

            // While the cover shows, the opening offers nothing and runs nothing.
            Send(presenter, "LateUpdate");
            player.transform.position = InTheCellar;
            Send(presenter, "LateUpdate");
            Assert.That(presenter.IsCovered, Is.True);
            builder.Begin(default(Ray), null);
            menu.AddOptionsAt(builder, hatchFloor);
            Assert.That(builder.Options, Is.Empty);
            var count = messages.Messages.Count;
            Assert.That(menu.ExecuteWorldMenuOption(examine), Is.False);
            Assert.That(messages.Messages.Count, Is.EqualTo(count));
        }

        [Test]
        public void EveryOpeningKindHasItsTexts()
        {
            var texts = FixtureTexts.Ui();
            foreach (var kind in new[] { TransitionOpeningKind.HatchDown, TransitionOpeningKind.StairsUp })
            {
                Assert.That(PlaceTransitionMenu.OptionText(kind, texts), Is.Not.Empty, kind.ToString());
                Assert.That(PlaceTransitionMenu.ExamineText(kind, texts), Is.Not.Empty, kind.ToString());
            }

            Assert.That(PlaceTransitionMenu.OptionText(TransitionOpeningKind.None, texts), Is.Empty);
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
