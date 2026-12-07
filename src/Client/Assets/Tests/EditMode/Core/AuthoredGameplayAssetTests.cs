using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Core;
using Mmorpg.Client.Editor;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.WorldActors;
using Mmorpg.Client.Worlds;
using Mmorpg.GameSimulation;
using Mmorpg.WorldData.Actors;
using Mmorpg.WorldData.Editor.Actors;
using Mmorpg.WorldData.Worlds;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Mmorpg.Client.Tests.EditMode
{
    public sealed class AuthoredGameplayAssetTests
    {
        private const string InputActionsPath = "Assets/Input/PlayerControls.inputactions";
        private const string LocalPlayerPrefabPath = "Assets/Prefabs/Player/LocalPlayer.prefab";
        private const string RemotePlayerPrefabPath = "Assets/Prefabs/Player/RemotePlayer.prefab";
        private const string DevelopmentWorld1ScenePath =
            "Assets/Scenes/DevelopmentWorld1.unity";
        private const string DevelopmentWorld2ScenePath =
            "Assets/Scenes/DevelopmentWorld2.unity";

        // The box colliders of the cellar stair in the pilot keep's model.
        private const string KeepCellarPrefix = "Col_Box_Ground_CellarStairs_";

        // The collider proxies of a cellar's model, which keep_cellar.py names alike in both
        // rooms, so the tests look for them below the room's group.
        private const string StairStep = "Col_Box_Stair_Step";
        private const string StairDownStep = "Col_Box_StairDown_Step";
        private const string StairwellCurbWest = "Col_Box_StairwellCurbWest";
        private const string StairwellCurbSouth = "Col_Box_StairwellCurbSouth";

        [Test]
        public void PlayerControlsDefinesRequiredGameplayActions()
        {
            var actions = AssetDatabase.LoadAssetAtPath<InputActionAsset>(InputActionsPath);

            Assert.That(actions, Is.Not.Null);
            Assert.That(actions.FindActionMap("Player", false), Is.Not.Null);
            foreach (var actionName in new[]
            {
                "Select",
                "ContextMenu",
                "PointerPosition",
                "CameraOrbit",
                "CameraOrbitDelta",
                "CameraRotate",
                "CameraZoom",
                "Cancel",
                "ToggleDebugMenu",
                "ToggleAdminMenu",
                "ToggleInventory",
                "ToggleCharacterInventory",
                "ToggleEquipmentInventory",
                "ToggleQuestLog"
            })
            {
                Assert.That(actions.FindAction(actionName, false), Is.Not.Null, actionName);
            }

            // Click-to-move replaced keyboard movement, sprint, jump, aim, mouse look, the
            // debug cursor toggle, and the crosshair interact key.
            foreach (var removedName in new[]
            {
                "Move", "Sprint", "Jump", "Aim", "Look", "ToggleDebugCursor", "Interact", "ToggleWorldDebug"
            })
            {
                Assert.That(actions.FindAction(removedName, false), Is.Null, removedName);
            }

            Assert.That(actions.FindAction("Select").bindings.Select(binding => binding.path),
                Does.Contain("<Mouse>/leftButton"));
            Assert.That(actions.FindAction("ContextMenu").bindings.Select(binding => binding.path),
                Does.Contain("<Mouse>/rightButton"));
            Assert.That(actions.FindAction("PointerPosition").bindings.Select(binding => binding.path),
                Does.Contain("<Pointer>/position"));
            Assert.That(actions.FindAction("CameraOrbit").bindings.Select(binding => binding.path),
                Does.Contain("<Mouse>/middleButton"));
            Assert.That(actions.FindAction("CameraOrbitDelta").bindings.Select(binding => binding.path),
                Does.Contain("<Mouse>/delta"));
            var rotatePaths = actions.FindAction("CameraRotate").bindings.Select(binding => binding.path);
            Assert.That(rotatePaths, Does.Contain("<Keyboard>/upArrow"));
            Assert.That(rotatePaths, Does.Contain("<Keyboard>/downArrow"));
            Assert.That(rotatePaths, Does.Contain("<Keyboard>/leftArrow"));
            Assert.That(rotatePaths, Does.Contain("<Keyboard>/rightArrow"));
            Assert.That(actions.FindAction("CameraZoom").bindings.Select(binding => binding.path),
                Does.Contain("<Mouse>/scroll/y"));
            Assert.That(actions.FindAction("Cancel").bindings.Select(binding => binding.path),
                Does.Contain("<Keyboard>/escape"));
            Assert.That(actions.FindAction("ToggleDebugMenu").bindings.Select(binding => binding.path),
                Does.Contain("<Keyboard>/f2"));
            Assert.That(actions.FindAction("ToggleAdminMenu").bindings.Select(binding => binding.path),
                Does.Contain("<Keyboard>/f3"));
            Assert.That(actions.FindAction("ToggleInventory").bindings.Select(binding => binding.path),
                Does.Contain("<Keyboard>/i"));
            Assert.That(actions.FindAction("ToggleCharacterInventory").bindings.Select(binding => binding.path),
                Does.Contain("<Keyboard>/b"));
            Assert.That(actions.FindAction("ToggleEquipmentInventory").bindings.Select(binding => binding.path),
                Does.Contain("<Keyboard>/c"));
            Assert.That(actions.FindAction("ToggleQuestLog").bindings.Select(binding => binding.path),
                Does.Contain("<Keyboard>/l"));
        }

        [Test]
        public void ClientConfigReferencesBundledGameplayCatalog()
        {
            var config = ClientConfig.Load(out var handle);
            try
            {
                Assert.That(handle.IsValid(), Is.True);
                Assert.That(config.ItemGameplayCatalog, Is.Not.Null);
                Assert.That(config.ItemGameplayCatalog.text, Does.Contain("\"catalogId\""));
                Assert.That(config.ItemGameplayCatalog.text, Does.Contain("\"revision\""));
                Assert.That(config.QuestCatalog, Is.Not.Null);
                Assert.That(config.QuestCatalog.text, Does.Contain("\"quests\""));
            }
            finally
            {
                ClientAssets.Release(handle);
            }
        }

        [Test]
        public void LocalPlayerPrefabOwnsColliderInputAndCamera()
        {
            var prefabRoot = PrefabUtility.LoadPrefabContents(LocalPlayerPrefabPath);

            try
            {
                var characterController = prefabRoot.GetComponent<CharacterController>();
                var characterBody = prefabRoot.GetComponent<CharacterBody>();
                var playerInput = prefabRoot.GetComponent<PlayerInput>();
                var localInput = prefabRoot.GetComponent<LocalPlayerInput>();
                var localController = prefabRoot.GetComponent<LocalPlayerController>();

                Assert.That(characterController, Is.Not.Null);
                Assert.That(characterBody, Is.Not.Null);
                Assert.That(characterController.minMoveDistance, Is.Zero);
                Assert.That(characterController.center.y,
                    Is.EqualTo((characterController.height * 0.5f) + characterController.skinWidth));
                var contactEnvelopeBottom = characterController.center.y
                    - (characterController.height * 0.5f)
                    - characterController.skinWidth;
                Assert.That(contactEnvelopeBottom, Is.Zero.Within(0.0001f));
                Assert.That(characterController.skinWidth, Is.EqualTo(0.035f).Within(0.0001f));
                Assert.That(playerInput, Is.Not.Null);
                Assert.That(playerInput.actions, Is.Not.Null);
                Assert.That(playerInput.actions.name, Is.EqualTo("PlayerControls"));
                Assert.That(playerInput.defaultActionMap, Is.EqualTo("Player"));
                Assert.That(localInput, Is.Not.Null);
                Assert.That(localController, Is.Not.Null);
                Assert.That(localController.CameraTarget, Is.Not.EqualTo(prefabRoot.transform));
                Assert.That(localController.CameraTarget.name, Is.EqualTo("CameraTarget"));

                var cameraController = localController.PlayerCamera;
                Assert.That(cameraController, Is.Not.Null);
                Assert.That(cameraController.name, Is.EqualTo("LocalPlayerCamera"));
                Assert.That(cameraController.transform.parent, Is.EqualTo(prefabRoot.transform));

                var playerCamera = cameraController.GetComponent<Camera>();
                Assert.That(playerCamera, Is.Not.Null);
                Assert.That(playerCamera.nearClipPlane, Is.EqualTo(0.05f));
                Assert.That(playerCamera.farClipPlane, Is.EqualTo(500f));
                Assert.That(playerInput.camera, Is.EqualTo(playerCamera));
                Assert.That(prefabRoot.GetComponentsInChildren<Camera>(true), Has.Length.EqualTo(1));
                Assert.That(prefabRoot.GetComponentsInChildren<AudioListener>(true), Has.Length.EqualTo(1));

                var cameraProperties = new SerializedObject(cameraController);
                Assert.That(cameraProperties.FindProperty("target").objectReferenceValue,
                    Is.EqualTo(localController.CameraTarget));
                Assert.That(cameraProperties.FindProperty("minimumDistance").floatValue,
                    Is.EqualTo(0.6f));
                Assert.That(cameraProperties.FindProperty("maximumDistance").floatValue,
                    Is.EqualTo(15f));
                Assert.That(cameraProperties.FindProperty("initialDistance").floatValue,
                    Is.EqualTo(12f));
                Assert.That(cameraProperties.FindProperty("minimumPitch").floatValue,
                    Is.EqualTo(10f));
                Assert.That(cameraProperties.FindProperty("maximumPitch").floatValue,
                    Is.EqualTo(80f));
                Assert.That(cameraProperties.FindProperty("initialPitch").floatValue,
                    Is.EqualTo(40f));
                Assert.That(cameraProperties.FindProperty("fieldOfView").floatValue,
                    Is.EqualTo(55f));
                Assert.That(cameraProperties.FindProperty("shoulderOffset"), Is.Null);
                Assert.That(cameraProperties.FindProperty("aimDistance"), Is.Null);

                var bodyProperties = new SerializedObject(characterBody);
                Assert.That(bodyProperties.FindProperty("controllerSkinWidthRatio").floatValue,
                    Is.EqualTo(0.1f));
                var playerVisual = prefabRoot.transform.Find("PlayerVisual");
                Assert.That(playerVisual, Is.Not.Null);
                Assert.That(playerVisual.parent, Is.EqualTo(prefabRoot.transform));
                Assert.That(playerVisual.localPosition.y, Is.Zero.Within(0.0001f));
                Assert.That(prefabRoot.transform.Find("GroundAnchor"), Is.Null);

                characterController.height = 3f;
                localController.RefreshCharacterDimensions();
                Assert.That(characterController.center.y,
                    Is.EqualTo(1.5f + characterController.skinWidth).Within(0.0001f));
                Assert.That(characterController.skinWidth,
                    Is.EqualTo(characterController.radius * 0.1f).Within(0.0001f));

                var colliders = prefabRoot.GetComponentsInChildren<Collider>(true);
                Assert.That(colliders, Has.Length.EqualTo(1));
                Assert.That(colliders[0], Is.SameAs(characterController));
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        [Test]
        public void OrbitCameraClampsTiltAndZoomAndKeepsTurning()
        {
            var cameraObject = new GameObject("OrbitCameraTest", typeof(Camera));
            try
            {
                var orbit = cameraObject.AddComponent<OrbitCameraController>();
                orbit.ApplyInput(Vector2.zero, Vector2.zero, 0f, 0f);
                Assert.That(orbit.Pitch, Is.EqualTo(40f));
                Assert.That(orbit.ZoomDistance, Is.EqualTo(12f));

                // Dragging up tilts toward the horizon until the 10 degree limit.
                orbit.ApplyInput(new Vector2(0f, 1000f), Vector2.zero, 0f, 0f);
                Assert.That(orbit.Pitch, Is.EqualTo(10f));
                orbit.ApplyInput(Vector2.zero, new Vector2(0f, 1f), 0f, 10f);
                Assert.That(orbit.Pitch, Is.EqualTo(80f));

                // One notch zooms in by 15 percent; many notches stop at the limits.
                orbit.ApplyInput(Vector2.zero, Vector2.zero, 1f, 0f);
                Assert.That(orbit.ZoomDistance, Is.EqualTo(10.2f).Within(0.0001f));
                for (var notch = 0; notch < 40; notch++)
                {
                    orbit.ApplyInput(Vector2.zero, Vector2.zero, -1f, 0f);
                }

                Assert.That(orbit.ZoomDistance, Is.EqualTo(15f));
                for (var notch = 0; notch < 40; notch++)
                {
                    orbit.ApplyInput(Vector2.zero, Vector2.zero, 1f, 0f);
                }

                Assert.That(orbit.ZoomDistance, Is.EqualTo(0.6f));

                // Turning wraps around instead of clamping.
                orbit.ApplyInput(new Vector2(4 * 360f, 0f), Vector2.zero, 0f, 0f);
                Assert.That(orbit.Yaw, Is.EqualTo(0f).Within(0.001f));
                orbit.ApplyInput(Vector2.zero, new Vector2(-1f, 0f), 0f, 0.5f);
                Assert.That(orbit.Yaw, Is.EqualTo(60f).Within(0.001f));
            }
            finally
            {
                Object.DestroyImmediate(cameraObject);
            }
        }

        // A building opens while one of its parts lies within the camera path margin of the line
        // from the camera's focus to where it wants to be, and a wall is cut while it lies within
        // that margin seen from above. The margin must open the building before the camera's
        // sphere touches it, and keep a building closed and a wall standing while the camera
        // looks along a wall that the character walks beside.
        [Test]
        public void TheCameraPathMarginLiesBetweenTheCameraAndTheCharacterRadius()
        {
            var prefabRoot = PrefabUtility.LoadPrefabContents(LocalPlayerPrefabPath);
            try
            {
                var cameraProperties = new SerializedObject(
                    prefabRoot.GetComponent<LocalPlayerController>().PlayerCamera);
                var cameraRadius = cameraProperties.FindProperty("collisionRadius").floatValue;
                Assert.That(cameraRadius, Is.LessThan(BuildingCutawayRules.CameraPathMargin));
                Assert.That(BuildingCutawayRules.CameraPathMargin, Is.LessThan(CharacterCollisionSettings.Default.Radius));
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        [Test]
        public void ClosestZoomKeepsTheCameraClearOfThePlayerBody()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(LocalPlayerPrefabPath);
            var instance = Object.Instantiate(prefab);
            var bakedMesh = new Mesh();

            try
            {
                var controller = instance.GetComponent<LocalPlayerController>();
                var cameraProperties = new SerializedObject(controller.PlayerCamera);
                var closestDistance = cameraProperties.FindProperty("minimumDistance").floatValue;
                var minimumPitch = cameraProperties.FindProperty("minimumPitch").floatValue;
                var maximumPitch = cameraProperties.FindProperty("maximumPitch").floatValue;
                var pivot = controller.CameraTarget.position;
                var slot = instance.GetComponentInChildren<PlayerBodySlot>(true);
                Assert.That(slot.Models.Models, Is.Not.Empty);

                // Every body model a player can show.
                foreach (var model in slot.Models.Models)
                {
                    Assert.That(slot.Show(model), Is.True, model.Name);
                    var bodyPoints = new List<Vector3>();
                    foreach (var renderer in instance.GetComponentsInChildren<SkinnedMeshRenderer>())
                    {
                        renderer.BakeMesh(bakedMesh, true);
                        var toWorld = Matrix4x4.TRS(
                            renderer.transform.position,
                            renderer.transform.rotation,
                            Vector3.one);
                        bodyPoints.AddRange(bakedMesh.vertices.Select(
                            vertex => toWorld.MultiplyPoint3x4(vertex)));
                    }

                    Assert.That(bodyPoints, Is.Not.Empty, model.Name);

                    // The closest zoom stays about 30 centimeters from the body at every tilt
                    // and all around the player; the bound leaves room for the pose.
                    for (var pitch = minimumPitch; pitch <= maximumPitch; pitch += 5f)
                    {
                        for (var yaw = 0f; yaw < 360f; yaw += 15f)
                        {
                            var direction = Quaternion.Euler(pitch, yaw, 0f) * Vector3.back;
                            var cameraPosition = pivot + (direction * closestDistance);
                            var clearance = bodyPoints.Min(
                                point => Vector3.Distance(point, cameraPosition));
                            Assert.That(clearance, Is.GreaterThan(0.2f), $"{model.Name}, pitch {pitch}, yaw {yaw}");
                        }
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(bakedMesh);
                Object.DestroyImmediate(instance);
            }
        }

        [Test]
        public void LocalPlayerPrefabBindsActionsWhenInstantiated()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(LocalPlayerPrefabPath);
            var instance = Object.Instantiate(prefab);

            try
            {
                var controller = instance.GetComponent<LocalPlayerController>();
                Assert.That(instance.GetComponent<LocalPlayerInput>().Initialize(), Is.True);
                Assert.That(controller.enabled, Is.True);

                var spawnPosition = new Vector3(2f, 3f, 4f);
                controller.Teleport(spawnPosition, Quaternion.Euler(0f, 90f, 0f));
                Assert.That(Vector3.Distance(instance.transform.position, spawnPosition),
                    Is.LessThan(0.0001f));
                Assert.That(Vector3.Distance(
                    instance.GetComponent<CharacterBody>().GroundPosition,
                    spawnPosition), Is.LessThan(0.0001f));
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

        [Test]
        public void RemotePlayerPrefabIsPresentationOnly()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(RemotePlayerPrefabPath);

            Assert.That(prefab, Is.Not.Null);
            Assert.That(prefab.GetComponent<RemotePlayerView>(), Is.Not.Null);
            // It shows one of the body models, which are presentation only as well.
            var models = prefab.GetComponentInChildren<PlayerBodySlot>(true).Models;
            Assert.That(models.Models, Is.Not.Empty);
            var presentations = new List<GameObject> { prefab };
            presentations.AddRange(models.Models.Select(model => model.Body.gameObject));
            foreach (var presentation in presentations)
            {
                Assert.That(presentation.GetComponentsInChildren<Collider>(true), Is.Empty, presentation.name);
                Assert.That(presentation.GetComponentsInChildren<Rigidbody>(true), Is.Empty, presentation.name);
                Assert.That(presentation.GetComponentsInChildren<Camera>(true), Is.Empty, presentation.name);
                Assert.That(presentation.GetComponentsInChildren<AudioListener>(true), Is.Empty, presentation.name);
                Assert.That(presentation.GetComponentsInChildren<PlayerInput>(true), Is.Empty, presentation.name);
            }

            Assert.That(models.Default.Body.GetComponentInChildren<Renderer>(true), Is.Not.Null);
        }

        [TestCase(DevelopmentWorld1ScenePath, "development-world-1")]
        [TestCase(DevelopmentWorld2ScenePath, "development-world-2")]
        public void DevelopmentWorldSceneUsesTheAuthoredWorldComposition(string scenePath, string worldId)
        {
            var manifest = DevelopmentWorldBuilder.LoadManifest(worldId);
            WithScene(scenePath, scene =>
            {
                var environment = FindGameObject(scene, "Environment");
                var gameplay = FindGameObject(scene, "Gameplay");
                var spawnPoint = FindGameObject(scene, "PlayerSpawn");
                var context = FindGameObject(scene, "WorldSceneContext");

                Assert.That(environment, Is.Not.Null);
                Assert.That(gameplay, Is.Not.Null);
                Assert.That(spawnPoint, Is.Not.Null);
                Assert.That(context, Is.Not.Null);
                // Remote players are roots of the scene, so no root gathers them.
                Assert.That(FindGameObject(scene, "EntityPresentationRoot"), Is.Null);
                Assert.That(FindGameObject(scene, "Main Camera"), Is.Null);
                Assert.That(FindGameObject(scene, "LocalPlayer"), Is.Null);
                Assert.That(spawnPoint.transform.parent, Is.EqualTo(gameplay.transform));

                // PlayerSpawn follows the World manifest, which the worker uses.
                Assert.That(
                    spawnPoint.transform.localPosition,
                    Is.EqualTo(new Vector3(manifest.spawn.x, manifest.spawn.y, manifest.spawn.z)));
                Assert.That(spawnPoint.transform.localEulerAngles.y, Is.EqualTo(manifest.spawn.yawDegrees).Within(0.001f));

                var contextProperties = new SerializedObject(context.GetComponent<WorldSceneContext>());
                var localPlayerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(LocalPlayerPrefabPath);
                Assert.That(contextProperties.FindProperty("localPlayerPrefab").objectReferenceValue,
                    Is.EqualTo(localPlayerPrefab.GetComponent<LocalPlayerController>()));
                Assert.That(contextProperties.FindProperty("playerSpawnPoint").objectReferenceValue,
                    Is.EqualTo(spawnPoint.transform));
                var remotePlayerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(RemotePlayerPrefabPath);
                Assert.That(contextProperties.FindProperty("remotePlayerPrefab").objectReferenceValue,
                    Is.EqualTo(remotePlayerPrefab.GetComponent<RemotePlayerView>()));
                Assert.That(contextProperties.FindProperty("entityPresentationRoot"), Is.Null);

                var authoring = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<WorldCollisionAuthoring>(true))
                    .Single();
                Assert.That(authoring.WorldId, Is.EqualTo(worldId));
                Assert.That(authoring.ChunkSize, Is.EqualTo(DevelopmentWorldBuilder.ChunkSize));
                Assert.That(authoring.CollisionRoot, Is.EqualTo(environment.transform));
                Assert.That(authoring.LayerMask, Is.EqualTo((uint)DevelopmentWorldBuilder.CollisionLayerMask));

                // Only bakeable colliders, nothing dynamic, and everything static.
                var colliders = environment.GetComponentsInChildren<Collider>(true);
                Assert.That(colliders.All(collider => !collider.isTrigger), Is.True);
                Assert.That(
                    colliders.All(collider => collider is BoxCollider
                        || collider is TerrainCollider
                        || (collider is MeshCollider mesh && !mesh.convex)),
                    Is.True);
                Assert.That(environment.GetComponentsInChildren<Rigidbody>(true), Is.Empty);
                Assert.That(environment.GetComponentsInChildren<Transform>(true)
                    .All(transform => transform.gameObject.isStatic), Is.True);

                // Labels are depth-tested world-space text that never takes pointer input.
                Assert.That(
                    environment.GetComponentsInChildren<Canvas>(true).All(canvas => canvas.renderMode == RenderMode.WorldSpace),
                    Is.True);
                Assert.That(environment.GetComponentsInChildren<UnityEngine.UI.GraphicRaycaster>(true), Is.Empty);
                Assert.That(
                    environment.GetComponentsInChildren<UnityEngine.UI.Graphic>(true).All(graphic => !graphic.raycastTarget),
                    Is.True);

                // The boundary walls' inner faces lie on the rectangle of the surface place, the
                // first place of kind surface, since the World's bounds also hold the underground
                // area, and every boundary wall lies south of the underground area.
                var bounds = manifest.places.First(place => place.kind == WorldPlaceKinds.Surface).bounds;
                Assert.That(DevelopmentWorldBuilder.SurfaceBounds(manifest), Is.SameAs(bounds));
                Assert.That(bounds.maximumZ, Is.LessThan(manifest.undergroundStartZ));
                AssertInnerFace(scene, "NorthWall", wall => wall.min.z, bounds.maximumZ);
                AssertInnerFace(scene, "SouthWall", wall => wall.max.z, bounds.minimumZ);
                AssertInnerFace(scene, "EastWall", wall => wall.min.x, bounds.maximumX);
                AssertInnerFace(scene, "WestWall", wall => wall.max.x, bounds.minimumX);
                foreach (var wallName in new[] { "NorthWall", "SouthWall", "EastWall", "WestWall" })
                {
                    var wall = FindGameObject(scene, wallName);
                    Assert.That(wall.transform.parent.name, Is.EqualTo("Boundaries"), wallName);
                    Assert.That(wall.GetComponent<BoxCollider>().bounds.max.z, Is.LessThan(manifest.undergroundStartZ), wallName);
                }

                var ground = GroundBounds(environment);
                Assert.That(ground.max.y, Is.EqualTo(manifest.groundHeight).Within(0.0001f));
                Assert.That(ground.min.x, Is.LessThanOrEqualTo(bounds.minimumX - 1f));
                Assert.That(ground.max.x, Is.GreaterThanOrEqualTo(bounds.maximumX + 1f));
            });
        }

        [Test]
        public void DevelopmentWorldOneIsTheStressArena()
        {
            WithScene(DevelopmentWorld1ScenePath, scene =>
            {
                foreach (var group in new[] { "Spawn", "Obstacles", "ServiceBooth", "GatheringField", "WolfPen", "Platform" })
                {
                    Assert.That(FindGameObject(scene, group), Is.Not.Null, group);
                }

                var environment = FindGameObject(scene, "Environment");
                Assert.That(environment.GetComponentsInChildren<TerrainCollider>(true), Is.Empty);
                Assert.That(environment.GetComponentsInChildren<MeshCollider>(true), Is.Empty);
            });
        }

        [Test]
        public void DevelopmentWorldTwoHasEveryTestZone()
        {
            WithScene(DevelopmentWorld2ScenePath, scene =>
            {
                foreach (var zone in new[]
                         {
                             "Town", "Roads", "MovementCourse", "Highlands", "CombatRange", "InterestRoad",
                             "WolfWoods", "Quarry", "Meadow", "Waterside", "KeepCellarEntry",
                             DevelopmentWorld2Builder.CellarGroupName, DevelopmentWorld2Builder.LowerCellarGroupName,
                             DevelopmentWorld2Builder.MineGroupName, DevelopmentWorld2Builder.MineMouthGroupName,
                             DevelopmentWorld2Builder.MineShaftTopGroupName
                         })
                {
                    Assert.That(FindGameObject(scene, zone), Is.Not.Null, zone);
                }

                var environment = FindGameObject(scene, "Environment");
                // The tunnel's arch and the keep's twelve mesh colliders, none of them convex.
                var keep = FindGameObject(scene, "PilotKeep").transform;
                var meshes = environment.GetComponentsInChildren<MeshCollider>(true);
                Assert.That(meshes.Count(mesh => !mesh.transform.IsChildOf(keep)), Is.EqualTo(1));
                Assert.That(meshes.Count(mesh => mesh.transform.IsChildOf(keep)), Is.EqualTo(12));
                Assert.That(meshes.All(mesh => !mesh.convex), Is.True);
                // The highlands, the waterside, and the mine's tiles.
                var mineTiles = DevelopmentWorld2Builder.MineTiles * DevelopmentWorld2Builder.MineTiles;
                Assert.That(environment.GetComponentsInChildren<TerrainCollider>(true).Length, Is.EqualTo(2 + mineTiles));
                var highlands = FindGameObject(scene, "HighlandsTerrain").GetComponent<Terrain>();
                Assert.That(highlands.transform.position, Is.EqualTo(DevelopmentWorld2Builder.HighlandsOrigin));
                Assert.That(highlands.terrainData.size, Is.EqualTo(DevelopmentWorld2Builder.HighlandsSize));
                var waterside = FindGameObject(scene, "WatersideTerrain").GetComponent<Terrain>();
                Assert.That(waterside.transform.position, Is.EqualTo(DevelopmentWorld2Builder.WatersideOrigin));
                Assert.That(waterside.terrainData.size, Is.EqualTo(DevelopmentWorld2Builder.WatersideSize));

                // The water carves its beds into the waterside terrain and paints them with sand.
                Assert.That(waterside.GetComponent<WorldBuilderTerrain>(), Is.Not.Null);
                Assert.That(waterside.GetComponent<WorldBuilderTerrain>().BedLayer.name, Is.EqualTo("TL_DevelopmentWorld2_Sand"));

                // One lake, one river, one sea, and the stream above the waterfall, each a
                // surface mesh without a collider that draws with the shared water material,
                // static but kept out of static batching, so the client can read its surface, and
                // no occluder, since it is seen through.
                var bodies = environment.GetComponentsInChildren<WaterBody>(true);
                Assert.That(
                    bodies.Select(body => body.BodyId + ":" + body.Kind),
                    Is.EquivalentTo(new[]
                    {
                        DevelopmentWorld2Builder.LakeBodyId + ":" + WaterBodyKind.Lake,
                        DevelopmentWorld2Builder.RiverBodyId + ":" + WaterBodyKind.River,
                        DevelopmentWorld2Builder.SeaBodyId + ":" + WaterBodyKind.Sea,
                        DevelopmentWorld2Builder.StreamBodyId + ":" + WaterBodyKind.River
                    }));
                foreach (var body in bodies)
                {
                    Assert.That(body.TryValidate(out var error), Is.True, error);
                    Assert.That(body.GetComponents<Collider>(), Is.Empty, body.name);
                    Assert.That(
                        GameObjectUtility.AreStaticEditorFlagsSet(body.gameObject, StaticEditorFlags.BatchingStatic),
                        Is.False,
                        body.name);
                    Assert.That(
                        GameObjectUtility.AreStaticEditorFlagsSet(body.gameObject, StaticEditorFlags.OccluderStatic),
                        Is.False,
                        body.name);
                    Assert.That(
                        GameObjectUtility.AreStaticEditorFlagsSet(body.gameObject, StaticEditorFlags.ContributeGI),
                        Is.True,
                        body.name);
                    Assert.That(
                        body.GetComponent<MeshRenderer>().sharedMaterial,
                        Is.EqualTo(AssetDatabase.LoadAssetAtPath<Material>(WaterAssets.SurfaceMaterialPath)),
                        body.name);
                }

                // The waterfall's sheet and the sea beyond the World and its seabed only show,
                // and the falling water and the sea beyond are seen through, so no occluders.
                var sheet = FindGameObject(scene, "WaterfallSheet");
                Assert.That(sheet.GetComponents<Collider>(), Is.Empty);
                Assert.That(GameObjectUtility.AreStaticEditorFlagsSet(sheet, StaticEditorFlags.OccluderStatic), Is.False);
                Assert.That(
                    sheet.GetComponent<MeshRenderer>().sharedMaterial,
                    Is.EqualTo(AssetDatabase.LoadAssetAtPath<Material>(WaterAssets.WaterfallMaterialPath)));
                var beyond = FindGameObject(scene, "SeaBeyondTheWorld");
                Assert.That(beyond.GetComponents<Collider>(), Is.Empty);
                Assert.That(GameObjectUtility.AreStaticEditorFlagsSet(beyond, StaticEditorFlags.OccluderStatic), Is.False);
                Assert.That(
                    beyond.GetComponent<MeshRenderer>().sharedMaterial,
                    Is.EqualTo(AssetDatabase.LoadAssetAtPath<Material>(WaterAssets.SurfaceMaterialPath)));
                Assert.That(FindGameObject(scene, "Seabed").GetComponents<Collider>(), Is.Empty);

                // World Builder shapes make all of it, so the water follows every rule of water
                // authoring, junctions included, and a rebuild changes nothing.
                Assert.That(WorldBuilder.Validate(scene).Select(issue => issue.ToString()), Is.Empty);
                Assert.That(WorldBuilder.Rebuild(scene), Is.False);
            });
        }

        // The keep's cellar stair and both cellars match the transitions of world.json: the keep's
        // stair lies in the builder's well and hole, and its volume covers its two lowest steps
        // behind curbs higher than a step; each cellar is its model on its place, whose stair's
        // steps stand where the builder's constants say and whose volume covers its top two
        // steps; the model's stairwell steps lie in the builder's well, whose volume covers the
        // two lowest behind the model's curbs higher than a step and the builder's black
        // collidable sides; each room's colliders cover its place's rectangle, its drawn pieces
        // are at most 8 m, and its black skin only shows.
        [Test]
        public void DevelopmentWorldTwoCellarMatchesItsTransition()
        {
            var manifest = DevelopmentWorldBuilder.LoadManifest(DevelopmentWorld2Builder.WorldId);
            var transition = manifest.transitions.Single(candidate => candidate.id == DevelopmentWorld2Builder.CellarTransitionId);
            var stairTransition = manifest.transitions.Single(candidate => candidate.id == DevelopmentWorld2Builder.CellarStairTransitionId);
            var place = manifest.places.Single(candidate => candidate.id == DevelopmentWorld2Builder.CellarPlaceId);
            var lowerPlace = manifest.places.Single(candidate => candidate.id == DevelopmentWorld2Builder.LowerCellarPlaceId);
            Assert.That(place.kind, Is.EqualTo(WorldPlaceKinds.Underground));
            Assert.That(lowerPlace.kind, Is.EqualTo(WorldPlaceKinds.Underground));
            Assert.That(transition.ends[0].placeId, Is.EqualTo(manifest.places.First(candidate => candidate.kind == WorldPlaceKinds.Surface).id));
            Assert.That(transition.ends[1].placeId, Is.EqualTo(place.id));
            Assert.That(stairTransition.ends[0].placeId, Is.EqualTo(place.id));
            Assert.That(stairTransition.ends[1].placeId, Is.EqualTo(lowerPlace.id));
            WithScene(DevelopmentWorld2ScenePath, scene =>
            {
                // The keep's cellar stair: the model's six steps, which descend toward +Z, lie in
                // the builder's well, the hole in the ground covers the well with its curbs, sill,
                // and lining, the volume covers the two lowest steps, and the dark at the far end
                // is black and collides below the far curb.
                var entry = transition.ends[0].volume;
                var keepWell = DevelopmentWorld2Builder.KeepCellarWell;
                var hole = DevelopmentWorld2Builder.KeepCellarHole;
                var keepSteps = Enumerable.Range(1, DevelopmentWorld2Builder.KeepCellarSteps)
                    .Select(step => FindGameObject(scene, KeepCellarPrefix + "Step" + step.ToString("00")).GetComponent<BoxCollider>().bounds)
                    .ToArray();
                for (var step = 0; step < keepSteps.Length; step++)
                {
                    var bounds = keepSteps[step];
                    Assert.That(bounds.min.x, Is.EqualTo(keepWell.xMin).Within(0.001f), "step " + (step + 1));
                    Assert.That(bounds.max.x, Is.EqualTo(keepWell.xMax).Within(0.001f), "step " + (step + 1));
                    Assert.That(bounds.min.z, Is.EqualTo(keepWell.yMin + (DevelopmentWorld2Builder.CellarStairTread * step)).Within(0.001f), "step " + (step + 1));
                    Assert.That(bounds.max.z, Is.EqualTo(keepWell.yMin + (DevelopmentWorld2Builder.CellarStairTread * (step + 1))).Within(0.001f), "step " + (step + 1));
                    Assert.That(bounds.max.y, Is.EqualTo(-DevelopmentWorld2Builder.CellarStairRise * (step + 1)).Within(0.001f), "step " + (step + 1));
                    Assert.That(bounds.min.y, Is.EqualTo(DevelopmentWorld2Builder.KeepCellarBottom).Within(0.001f), "step " + (step + 1));
                }

                var lining = PiecesBounds(scene, new[] { "Sill", "CurbEast", "CurbSouth", "LiningWest" }
                    .Select(piece => KeepCellarPrefix + piece).ToArray());
                Assert.That(hole.xMin, Is.EqualTo(lining.min.x).Within(0.001f));
                Assert.That(hole.xMax, Is.EqualTo(lining.max.x).Within(0.001f));
                Assert.That(hole.yMin, Is.EqualTo(lining.min.z).Within(0.001f));
                Assert.That(hole.yMax, Is.EqualTo(lining.max.z).Within(0.001f));
                foreach (var curb in new[] { "CurbEast", "CurbSouth" })
                {
                    var bounds = FindGameObject(scene, KeepCellarPrefix + curb).GetComponent<BoxCollider>().bounds;
                    Assert.That(bounds.max.y, Is.GreaterThan(DevelopmentWorldBuilder.StepHeight), curb);
                }

                var lowestStep = keepSteps[keepSteps.Length - 1];
                var aboveLowestStep = keepSteps[keepSteps.Length - 2];
                Assert.That(entry.minimumX, Is.EqualTo(lowestStep.min.x).Within(0.001f));
                Assert.That(entry.maximumX, Is.EqualTo(lowestStep.max.x).Within(0.001f));
                Assert.That(entry.minimumZ, Is.EqualTo(aboveLowestStep.min.z).Within(0.001f));
                Assert.That(entry.maximumZ, Is.EqualTo(lowestStep.max.z).Within(0.001f));
                Assert.That(entry.minimumY, Is.LessThan(lowestStep.max.y - 0.1f));
                Assert.That(entry.maximumY, Is.InRange(aboveLowestStep.max.y + 0.01f, 0f));
                Assert.That(entry.maximumY, Is.GreaterThan(keepSteps[keepSteps.Length - 3].max.y));

                Assert.That(FindGameObject(scene, "KeepCellarEntry").transform.parent.name, Is.EqualTo("Town"));
                var dark = FindGameObject(scene, "CellarEntryDark");
                Assert.That(AssetDatabase.GetAssetPath(dark.GetComponent<MeshRenderer>().sharedMaterial), Is.EqualTo(DevelopmentWorldPalette.VoidMaterialPath));
                var darkBounds = dark.GetComponent<BoxCollider>().bounds;
                var farCurb = FindGameObject(scene, KeepCellarPrefix + "CurbSouth").GetComponent<BoxCollider>().bounds;
                Assert.That(darkBounds.min.x, Is.EqualTo(farCurb.min.x).Within(0.001f));
                Assert.That(darkBounds.max.x, Is.EqualTo(farCurb.max.x).Within(0.001f));
                Assert.That(darkBounds.min.z, Is.EqualTo(farCurb.min.z).Within(0.001f));
                Assert.That(darkBounds.max.z, Is.EqualTo(farCurb.max.z).Within(0.001f));
                Assert.That(darkBounds.max.y, Is.EqualTo(farCurb.min.y).Within(0.001f));
                Assert.That(darkBounds.min.y, Is.EqualTo(DevelopmentWorld2Builder.KeepCellarBottom).Within(0.001f));

                // Nothing flat on the ground is drawn over the hole, such as a decal of the town,
                // which would cover the stair. The keep's own floor is open over the well. A
                // triangle counts by its own extent, since a ring such as the seabed surrounds
                // the hole without covering it.
                foreach (var renderer in scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<MeshRenderer>()))
                {
                    var flat = renderer.bounds;
                    var mesh = renderer.GetComponent<MeshFilter>()?.sharedMesh;
                    if (mesh == null || renderer.name == "Ground_Floor" || flat.size.y > 0.1f || flat.max.y < -0.1f || flat.min.y > 0.3f)
                    {
                        continue;
                    }

                    var vertices = mesh.vertices.Select(vertex => renderer.transform.TransformPoint(vertex)).ToArray();
                    var triangles = mesh.triangles;
                    for (var index = 0; index < triangles.Length; index += 3)
                    {
                        var a = vertices[triangles[index]];
                        var b = vertices[triangles[index + 1]];
                        var c = vertices[triangles[index + 2]];
                        Assert.That(
                            Mathf.Max(a.x, b.x, c.x) <= hole.xMin + 0.001f || Mathf.Min(a.x, b.x, c.x) >= hole.xMax - 0.001f
                                || Mathf.Max(a.z, b.z, c.z) <= hole.yMin + 0.001f || Mathf.Min(a.z, b.z, c.z) >= hole.yMax - 0.001f,
                            Is.True,
                            renderer.name + " lies over the hole of the keep's cellar stair.");
                    }
                }

                AssertStairHoldsItsVolume(scene, DevelopmentWorld2Builder.CellarGroupName, place.bounds, transition.ends[1].volume);
                AssertStairHoldsItsVolume(scene, DevelopmentWorld2Builder.LowerCellarGroupName, lowerPlace.bounds, stairTransition.ends[1].volume);

                // The stairwell: the model's six steps lie in the builder's well, descend toward -Z
                // from the floor, and stand on the black bottom, its volume covers the two lowest
                // of them, and below the floor the well is black and collides.
                var well = stairTransition.ends[0].volume;
                var prefix = DevelopmentWorld2Builder.CellarPrefix;
                var group = DevelopmentWorld2Builder.CellarGroupName;
                var stairwell = DevelopmentWorld2Builder.CellarStairwell;
                var steps = Enumerable.Range(1, DevelopmentWorld2Builder.StairwellSteps)
                    .Select(step => RoomPiece(scene, group, StairDownStep + step.ToString("00")).GetComponent<BoxCollider>().bounds)
                    .ToArray();
                var bottom = FindGameObject(scene, prefix + "StairwellVoidBottom").GetComponent<BoxCollider>().bounds;
                for (var step = 0; step < steps.Length; step++)
                {
                    var bounds = steps[step];
                    var name = "stairwell step " + (step + 1);
                    Assert.That(bounds.min.x, Is.EqualTo(stairwell.xMin).Within(0.001f), name);
                    Assert.That(bounds.max.x, Is.EqualTo(stairwell.xMax).Within(0.001f), name);
                    Assert.That(bounds.max.z, Is.EqualTo(stairwell.yMax - (DevelopmentWorld2Builder.CellarStairTread * step)).Within(0.001f), name);
                    Assert.That(bounds.min.z, Is.EqualTo(stairwell.yMax - (DevelopmentWorld2Builder.CellarStairTread * (step + 1))).Within(0.001f), name);
                    Assert.That(bounds.max.y, Is.EqualTo(-DevelopmentWorld2Builder.CellarStairRise * (step + 1)).Within(0.001f), name);
                    Assert.That(bounds.min.y, Is.EqualTo(bottom.max.y).Within(0.001f), name);
                }

                Assert.That(steps[steps.Length - 1].min.z, Is.EqualTo(stairwell.yMin).Within(0.001f));
                var lowest = steps[steps.Length - 1];
                var aboveLowest = steps[steps.Length - 2];
                var third = steps[steps.Length - 3];
                Assert.That(well.minimumX, Is.EqualTo(lowest.min.x).Within(0.001f));
                Assert.That(well.maximumX, Is.EqualTo(lowest.max.x).Within(0.001f));
                Assert.That(well.minimumZ, Is.EqualTo(lowest.min.z).Within(0.001f));
                Assert.That(well.maximumZ, Is.EqualTo(aboveLowest.max.z).Within(0.001f));
                Assert.That(well.minimumY, Is.LessThan(lowest.max.y - 0.1f));
                // A body on the fifth step still rests on the fourth step's edge, so the volume
                // reaches above the fourth step's top, and below the floor.
                Assert.That(well.maximumY, Is.InRange(aboveLowest.max.y + 0.01f, 0f));
                Assert.That(well.maximumY, Is.GreaterThan(third.max.y));
                // The model's curbs, HatchCurbWidth wide, close the well's west side and its south
                // end on the floor, higher than a step.
                var curbWest = RoomPiece(scene, group, StairwellCurbWest).GetComponent<BoxCollider>().bounds;
                var curbSouth = RoomPiece(scene, group, StairwellCurbSouth).GetComponent<BoxCollider>().bounds;
                var curbWidth = DevelopmentWorld2Builder.HatchCurbWidth;
                Assert.That(curbWest.max.x, Is.EqualTo(stairwell.xMin).Within(0.001f));
                Assert.That(curbWest.min.x, Is.EqualTo(stairwell.xMin - curbWidth).Within(0.001f));
                Assert.That(curbWest.min.z, Is.EqualTo(stairwell.yMin - curbWidth).Within(0.001f));
                Assert.That(curbWest.max.z, Is.EqualTo(stairwell.yMax).Within(0.001f));
                Assert.That(curbSouth.min.x, Is.EqualTo(stairwell.xMin).Within(0.001f));
                Assert.That(curbSouth.max.x, Is.EqualTo(stairwell.xMax).Within(0.001f));
                Assert.That(curbSouth.min.z, Is.EqualTo(stairwell.yMin - curbWidth).Within(0.001f));
                Assert.That(curbSouth.max.z, Is.EqualTo(stairwell.yMin).Within(0.001f));
                foreach (var (curb, bounds) in new[] { (StairwellCurbWest, curbWest), (StairwellCurbSouth, curbSouth) })
                {
                    Assert.That(bounds.min.y, Is.EqualTo(0f).Within(0.001f), curb);
                    Assert.That(bounds.max.y, Is.EqualTo(DevelopmentWorld2Builder.HatchCurbHeight).Within(0.001f), curb);
                    Assert.That(bounds.max.y, Is.GreaterThan(DevelopmentWorldBuilder.StepHeight), curb);
                }

                foreach (var side in new[] { "West", "East", "South", "North", "Bottom" })
                {
                    var name = prefix + "StairwellVoid" + side;
                    var box = FindGameObject(scene, name);
                    Assert.That(box.GetComponent<BoxCollider>(), Is.Not.Null, name);
                    Assert.That(AssetDatabase.GetAssetPath(box.GetComponent<MeshRenderer>().sharedMaterial), Is.EqualTo(DevelopmentWorldPalette.VoidMaterialPath), name);
                    Assert.That(box.GetComponent<BoxCollider>().bounds.max.y, Is.LessThanOrEqualTo(-0.5f + 0.001f), name);
                }

                AssertCellarRoom(scene, DevelopmentWorld2Builder.CellarGroupName, DevelopmentWorld2Builder.CellarAsset, prefix, place.bounds);
                AssertCellarRoom(scene, DevelopmentWorld2Builder.LowerCellarGroupName, DevelopmentWorld2Builder.LowerCellarAsset,
                    DevelopmentWorld2Builder.LowerCellarPrefix, lowerPlace.bounds);
            });
        }

        // Development World 2's ground leaves the hole over the keep's cellar stair: four boxes
        // below the group Ground, each 0.5 m thick with its top at 0, tile the one box's square
        // without overlap and leave exactly the hole, and the top face of each draws the UVs that
        // the one box's top face had at the same world position, so the meter grid runs on across
        // the seams. The test reads the directions of the cube primitive's top face UVs from the
        // primitive itself.
        [Test]
        public void DevelopmentWorldTwoGroundLeavesTheCellarHoleWithAnUnbrokenGrid()
        {
            var size = DevelopmentWorld2Builder.GroundSize;
            var half = size * 0.5f;
            var hole = DevelopmentWorld2Builder.KeepCellarHole;

            // The one box's top face UV is an affine function of its local X and Z, here fitted
            // to three corners of the primitive's top face and checked on the fourth.
            var primitive = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var cube = primitive.GetComponent<MeshFilter>().sharedMesh;
            Object.DestroyImmediate(primitive);
            var top = Enumerable.Range(0, cube.vertexCount).Where(index => cube.normals[index].y > 0.5f).ToArray();
            Assert.That(top.Length, Is.EqualTo(4));
            Vector2 Corner(float x, float z) => cube.uv[top.Single(index =>
                Mathf.Approximately(cube.vertices[index].x, x) && Mathf.Approximately(cube.vertices[index].z, z))];
            var origin = Corner(-0.5f, -0.5f);
            var alongX = Corner(0.5f, -0.5f) - origin;
            var alongZ = Corner(-0.5f, 0.5f) - origin;
            Assert.That(Vector2.Distance(Corner(0.5f, 0.5f), origin + alongX + alongZ), Is.LessThan(0.0001f));
            Vector2 OldUv(float worldX, float worldZ) =>
                origin + (alongX * ((worldX / size) + 0.5f)) + (alongZ * ((worldZ / size) + 0.5f));

            WithScene(DevelopmentWorld2ScenePath, scene =>
            {
                var ground = FindGameObject(scene, "Environment").transform.Find(DevelopmentWorldBuilder.GroundName);
                Assert.That(ground.GetComponent<Collider>(), Is.Null);
                var pieces = ground.GetComponentsInChildren<BoxCollider>(true);
                Assert.That(pieces.Length, Is.EqualTo(4));
                var rects = new List<Rect>();
                foreach (var piece in pieces)
                {
                    var bounds = piece.bounds;
                    Assert.That(bounds.max.y, Is.EqualTo(0f).Within(0.0001f), piece.name);
                    Assert.That(bounds.size.y, Is.EqualTo(DevelopmentWorldBuilder.GroundThickness).Within(0.0001f), piece.name);
                    Assert.That(bounds.min.x, Is.GreaterThanOrEqualTo(-half - 0.001f), piece.name);
                    Assert.That(bounds.max.x, Is.LessThanOrEqualTo(half + 0.001f), piece.name);
                    Assert.That(bounds.min.z, Is.GreaterThanOrEqualTo(-half - 0.001f), piece.name);
                    Assert.That(bounds.max.z, Is.LessThanOrEqualTo(half + 0.001f), piece.name);
                    var rect = Rect.MinMaxRect(bounds.min.x, bounds.min.z, bounds.max.x, bounds.max.z);
                    Assert.That(OverlapDepth(rect, hole), Is.LessThan(0.001f), piece.name + " covers the hole");
                    rects.Add(rect);

                    // Every top face vertex has the one box's UV at its world position.
                    var transform = piece.transform;
                    var mesh = piece.GetComponent<MeshFilter>().sharedMesh;
                    Assert.That(AssetDatabase.Contains(mesh), Is.False, piece.name + " keeps its mesh in the scene");
                    Assert.That(piece.GetComponent<MeshRenderer>().sharedMaterial, Is.SameAs(
                        AssetDatabase.LoadAssetAtPath<Material>(DevelopmentWorldPalette.MaterialDirectory + "/M_DevelopmentWorld2_Ground.mat")), piece.name);
                    var vertices = mesh.vertices;
                    var normals = mesh.normals;
                    var uvs = mesh.uv;
                    var topVertices = 0;
                    for (var index = 0; index < vertices.Length; index++)
                    {
                        if (normals[index].y <= 0.5f)
                        {
                            continue;
                        }

                        topVertices++;
                        var world = transform.TransformPoint(vertices[index]);
                        Assert.That(Vector2.Distance(uvs[index], OldUv(world.x, world.z)), Is.LessThan(0.00001f),
                            piece.name + " at " + world.ToString("F2"));
                    }

                    Assert.That(topVertices, Is.EqualTo(4), piece.name);
                }

                for (var first = 0; first < rects.Count; first++)
                {
                    for (var second = first + 1; second < rects.Count; second++)
                    {
                        Assert.That(OverlapDepth(rects[first], rects[second]), Is.LessThan(0.001f), pieces[first].name + " and " + pieces[second].name);
                    }
                }

                // Inside the square, without overlap, and off the hole: the pieces leave exactly
                // the hole when their areas add up to the square's without it.
                var area = rects.Sum(rect => (double)rect.width * rect.height);
                Assert.That(area, Is.EqualTo(((double)size * size) - ((double)hole.width * hole.height)).Within(0.05));
            });
        }

        // How far two rectangles reach into each other: the narrower side of their overlap, 0 when
        // they only touch. Unlike the area it does not grow with a shared edge's length, along
        // which float rounding 190 m from the origin leaves a sliver of a few micrometers.
        private static float OverlapDepth(Rect first, Rect second)
        {
            var width = Mathf.Min(first.xMax, second.xMax) - Mathf.Max(first.xMin, second.xMin);
            var depth = Mathf.Min(first.yMax, second.yMax) - Mathf.Max(first.yMin, second.yMin);
            return width > 0f && depth > 0f ? Mathf.Min(width, depth) : 0f;
        }

        // Every light of the two cellars and the mine is a realtime point light without shadows
        // or a cookie, and at most three of them reach any lit piece of a room, the mine's floor
        // meshes among them, so the player's own light is the fourth of URP's four lights per
        // object. Every room's lights are its model's, and so are its lit pieces besides the
        // mine's floor meshes. A light reaches a piece when the sphere of its range meets the
        // piece's bounds; the unlit void takes no light, while a model's glowing flame is lit and
        // counts. The mine's terrain is not drawn. The scene keeps one directional light, the sun.
        [Test]
        public void DevelopmentWorldTwoUndergroundKeepsTheLightRule()
        {
            WithScene(DevelopmentWorld2ScenePath, scene =>
            {
                var groups = new[]
                {
                    DevelopmentWorld2Builder.CellarGroupName,
                    DevelopmentWorld2Builder.LowerCellarGroupName,
                    DevelopmentWorld2Builder.MineGroupName
                };
                foreach (var groupName in groups)
                {
                    var room = FindGameObject(scene, groupName);
                    var lights = room.GetComponentsInChildren<Light>(true);
                    Assert.That(lights, Is.Not.Empty, groupName);
                    foreach (var light in lights)
                    {
                        Assert.That(light.type, Is.EqualTo(LightType.Point), light.transform.parent.name);
                        Assert.That(light.shadows, Is.EqualTo(LightShadows.None), light.transform.parent.name);
                        Assert.That(light.cookie, Is.Null, light.transform.parent.name);
                        Assert.That(light.lightmapBakeType, Is.EqualTo(LightmapBakeType.Realtime), light.transform.parent.name);
                    }

                    var lit = room.GetComponentsInChildren<MeshRenderer>(true)
                        .Where(renderer => renderer.sharedMaterial.shader.name != DevelopmentWorldPalette.UnlitShaderName)
                        .ToArray();
                    Assert.That(lit, Is.Not.Empty, groupName);
                    foreach (var renderer in lit)
                    {
                        var bounds = renderer.bounds;
                        var reaching = lights.Count(light => bounds.SqrDistance(light.transform.position) <= light.range * light.range);
                        Assert.That(reaching, Is.LessThanOrEqualTo(DevelopmentWorld2Builder.MaximumLightsPerPiece), renderer.name);
                    }
                }

                // The mine's floor meshes count among the lit pieces above, and it draws no
                // terrain. Its five torches are its model's, and none stands east or south of its
                // hall, so the side drift and the far passages stay dark.
                var mine = FindGameObject(scene, DevelopmentWorld2Builder.MineGroupName);
                var mineLights = mine.GetComponentsInChildren<Light>(true);
                Assert.That(mine.GetComponentsInChildren<Terrain>(true), Is.Empty);
                Assert.That(
                    mine.GetComponentsInChildren<MeshRenderer>(true)
                        .Count(renderer => renderer.name.StartsWith(DevelopmentWorld2Builder.MinePrefix + "Floor_", System.StringComparison.Ordinal)
                            && renderer.sharedMaterial.shader.name != DevelopmentWorldPalette.UnlitShaderName),
                    Is.GreaterThan(0));
                var mineModel = MineModel(scene).transform;
                Assert.That(mineLights, Has.Length.EqualTo(5));
                Assert.That(mineLights.All(light => light.transform.IsChildOf(mineModel)), Is.True, "A light of the mine is not its model's.");
                Assert.That(
                    mineLights.All(light => light.transform.position.x < DevelopmentWorld2Builder.MineHall.xMax + 1f
                        && light.transform.position.z > DevelopmentWorld2Builder.MineHall.yMin - 1f),
                    Is.True,
                    "A torch of the mine stands beyond the hall.");

                Assert.That(
                    scene.GetRootGameObjects()
                        .SelectMany(root => root.GetComponentsInChildren<Light>(true))
                        .Count(light => light.type == LightType.Directional),
                    Is.EqualTo(1));
            });
        }

        // The mine below the quarry matches its place and transitions in world.json: its terrain
        // tiles cover the place unrotated, share their edge heights, and are collision only, a
        // TerrainCollider without a Terrain or a terrain layer; its model stands unturned on the
        // place's south-west corner; the model's pillars
        // are as high as the rock under a black top; its chasm's curbs and the bridge's rails are
        // higher than a step; each framed opening's floor is its end's volume; and the shaft's
        // top is a hatch, a black square with a curb higher than a step.
        [Test]
        public void DevelopmentWorldTwoMineMatchesItsTransitions()
        {
            var manifest = DevelopmentWorldBuilder.LoadManifest(DevelopmentWorld2Builder.WorldId);
            var place = manifest.places.Single(candidate => candidate.id == DevelopmentWorld2Builder.MinePlaceId);
            var surface = manifest.places.First(candidate => candidate.kind == WorldPlaceKinds.Surface).id;
            var mouth = manifest.transitions.Single(candidate => candidate.id == DevelopmentWorld2Builder.MineMouthTransitionId);
            var shaft = manifest.transitions.Single(candidate => candidate.id == DevelopmentWorld2Builder.MineShaftTransitionId);
            Assert.That(place.kind, Is.EqualTo(WorldPlaceKinds.Underground));
            Assert.That(mouth.ends.Select(end => end.placeId), Is.EqualTo(new[] { surface, place.id }));
            Assert.That(shaft.ends.Select(end => end.placeId), Is.EqualTo(new[] { place.id, surface }));
            WithScene(DevelopmentWorld2ScenePath, scene =>
            {
                Assert.That(FindGameObject(scene, DevelopmentWorld2Builder.MineGroupName).transform.parent.name, Is.EqualTo("Environment"));
                Assert.That(FindGameObject(scene, DevelopmentWorld2Builder.MineMouthGroupName).transform.parent.name, Is.EqualTo("Quarry"));

                const int tiles = DevelopmentWorld2Builder.MineTiles;
                var size = DevelopmentWorld2Builder.MineTileSize;
                var terrains = new TerrainCollider[tiles, tiles];
                Assert.That(FindGameObject(scene, DevelopmentWorld2Builder.MineGroupName).GetComponentsInChildren<Terrain>(true), Is.Empty);
                for (var tileZ = 0; tileZ < tiles; tileZ++)
                {
                    for (var tileX = 0; tileX < tiles; tileX++)
                    {
                        var name = DevelopmentWorld2Builder.MinePrefix + "Terrain_" + tileX + "_" + tileZ;
                        var terrain = FindGameObject(scene, name).GetComponent<TerrainCollider>();
                        terrains[tileX, tileZ] = terrain;
                        Assert.That(terrain.transform.parent.name, Is.EqualTo(DevelopmentWorld2Builder.MineGroupName), name);
                        Assert.That(terrain.transform.position, Is.EqualTo(new Vector3(
                            place.bounds.minimumX + (tileX * size),
                            DevelopmentWorld2Builder.MineTerrainBottom,
                            place.bounds.minimumZ + (tileZ * size))), name);
                        Assert.That(terrain.transform.rotation, Is.EqualTo(Quaternion.identity), name);
                        Assert.That(terrain.transform.lossyScale, Is.EqualTo(Vector3.one), name);
                        Assert.That(terrain.terrainData.size, Is.EqualTo(new Vector3(size, DevelopmentWorld2Builder.MineTerrainHeight, size)), name);
                        Assert.That(terrain.terrainData.heightmapResolution, Is.EqualTo(DevelopmentWorld2Builder.MineHeightmapResolution), name);
                        Assert.That(terrain.terrainData.terrainLayers, Is.Empty, name);
                        Assert.That(terrain.GetComponent<Renderer>(), Is.Null, name);
                    }
                }

                // Neighboring tiles share every sample of their common edge.
                var last = DevelopmentWorld2Builder.MineHeightmapResolution - 1;
                for (var tileZ = 0; tileZ < tiles; tileZ++)
                {
                    for (var tileX = 0; tileX < tiles; tileX++)
                    {
                        for (var sample = 0; sample <= last; sample++)
                        {
                            if (tileX + 1 < tiles)
                            {
                                Assert.That(
                                    terrains[tileX + 1, tileZ].terrainData.GetHeight(0, sample),
                                    Is.EqualTo(terrains[tileX, tileZ].terrainData.GetHeight(last, sample)),
                                    "east edge of tile " + tileX + "_" + tileZ);
                            }

                            if (tileZ + 1 < tiles)
                            {
                                Assert.That(
                                    terrains[tileX, tileZ + 1].terrainData.GetHeight(sample, 0),
                                    Is.EqualTo(terrains[tileX, tileZ].terrainData.GetHeight(sample, last)),
                                    "north edge of tile " + tileX + "_" + tileZ);
                            }
                        }
                    }
                }

                var model = MineModel(scene).transform;
                Assert.That(model.parent, Is.EqualTo(FindGameObject(scene, DevelopmentWorld2Builder.MineGroupName).transform));
                Assert.That(model.position, Is.EqualTo(new Vector3(place.bounds.minimumX, 0f, place.bounds.minimumZ)));
                Assert.That(model.rotation, Is.EqualTo(Quaternion.identity));
                Assert.That(model.lossyScale, Is.EqualTo(Vector3.one));

                // The pillars, the curbs, the deck, and the rails are the model's colliders.
                var prefix = DevelopmentWorld2Builder.MinePrefix;
                for (var index = 1; index <= DevelopmentWorld2Builder.MinePillars.Length; index++)
                {
                    var pillar = MinePiece(scene, "Col_Box_Pillar" + index.ToString("00")).GetComponent<BoxCollider>().bounds;
                    var middle = DevelopmentWorld2Builder.MinePillars[index - 1];
                    Assert.That(pillar.center.x, Is.EqualTo(middle.x).Within(0.001f));
                    Assert.That(pillar.center.z, Is.EqualTo(middle.y).Within(0.001f));
                    Assert.That(pillar.size.x, Is.EqualTo(DevelopmentWorld2Builder.MinePillarSize).Within(0.001f));
                    Assert.That(pillar.size.z, Is.EqualTo(DevelopmentWorld2Builder.MinePillarSize).Within(0.001f));
                    Assert.That(pillar.min.y, Is.EqualTo(DevelopmentWorld2Builder.MineHallFloor).Within(0.001f));
                    Assert.That(pillar.size.y, Is.EqualTo(DevelopmentWorld2Builder.MineWallHeight).Within(0.001f));
                    var top = FindGameObject(scene, prefix + "Pillar" + index.ToString("00") + "Top");
                    Assert.That(AssetDatabase.GetAssetPath(top.GetComponent<MeshRenderer>().sharedMaterial), Is.EqualTo(DevelopmentWorldPalette.VoidMaterialPath));
                    Assert.That(top.GetComponent<Renderer>().bounds.min.y, Is.GreaterThanOrEqualTo(pillar.max.y));
                }

                foreach (var curb in new[] { "ChasmCurbWestSouth", "ChasmCurbWestNorth", "ChasmCurbEastSouth", "ChasmCurbEastNorth" })
                {
                    var bounds = MinePiece(scene, "Col_Box_" + curb).GetComponent<BoxCollider>().bounds;
                    Assert.That(bounds.max.y, Is.GreaterThan(DevelopmentWorld2Builder.MineUpperFloor + DevelopmentWorldBuilder.StepHeight), curb);
                }

                var deck = MinePiece(scene, "Col_Box_BridgeDeck").GetComponent<BoxCollider>().bounds;
                foreach (var rail in new[] { "BridgeRailSouth", "BridgeRailNorth" })
                {
                    var bounds = MinePiece(scene, "Col_Box_" + rail).GetComponent<BoxCollider>().bounds;
                    Assert.That(bounds.max.y, Is.GreaterThan(deck.max.y + DevelopmentWorldBuilder.StepHeight), rail);
                    Assert.That(bounds.min.x, Is.LessThanOrEqualTo(deck.min.x + 0.001f), rail);
                    Assert.That(bounds.max.x, Is.GreaterThanOrEqualTo(deck.max.x - 0.001f), rail);
                }

                // Each framed opening's black floor is its end's volume, seen from above.
                AssertFloorIsTheVolume(scene, DevelopmentWorld2Builder.MineMouthPrefix + "Floor", mouth.ends[0].volume);
                AssertFloorIsTheVolume(scene, DevelopmentWorld2Builder.MineEntryPrefix + "Floor", mouth.ends[1].volume);
                AssertFloorIsTheVolume(scene, DevelopmentWorld2Builder.MineShaftPrefix + "Floor", shaft.ends[0].volume);

                var square = DevelopmentWorld2Builder.MineShaftTop;
                var shaftTop = shaft.ends[1].volume;
                Assert.That(shaftTop.minimumX, Is.EqualTo(square.xMin + 0.3f).Within(0.001f));
                Assert.That(shaftTop.maximumX, Is.EqualTo(square.xMax - 0.3f).Within(0.001f));
                Assert.That(shaftTop.minimumZ, Is.EqualTo(square.yMin + 0.3f).Within(0.001f));
                Assert.That(shaftTop.maximumZ, Is.EqualTo(square.yMax - 0.3f).Within(0.001f));
                var topPrefix = DevelopmentWorld2Builder.MineShaftTopPrefix;
                Assert.That(FindGameObject(scene, topPrefix + "Opening").GetComponent<Collider>(), Is.Null);
                foreach (var curb in new[] { "CurbWest", "CurbSouth", "CurbEast" })
                {
                    var bounds = FindGameObject(scene, topPrefix + curb).GetComponent<BoxCollider>().bounds;
                    Assert.That(bounds.max.y, Is.GreaterThan(DevelopmentWorldBuilder.StepHeight), curb);
                }

                Assert.That(FindGameObject(scene, topPrefix + "Sill").GetComponent<Collider>(), Is.Null);
            });
        }

        // The bounds of the black floor of a framed opening match the volume across X and Z.
        private static void AssertFloorIsTheVolume(Scene scene, string floorName, WorldVolumeDocument volume)
        {
            var floor = FindGameObject(scene, floorName).GetComponent<Renderer>().bounds;
            Assert.That(floor.min.x, Is.EqualTo(volume.minimumX).Within(0.01f), floorName);
            Assert.That(floor.max.x, Is.EqualTo(volume.maximumX).Within(0.01f), floorName);
            Assert.That(floor.min.z, Is.EqualTo(volume.minimumZ).Within(0.01f), floorName);
            Assert.That(floor.max.z, Is.EqualTo(volume.maximumZ).Within(0.01f), floorName);
            Assert.That(volume.minimumY, Is.LessThanOrEqualTo(floor.min.y), floorName);
        }

        // A cellar's stair up, the model's steps, stands where the builder's constants say: along
        // the west wall's inner face, CellarStairWidth wide, its steps rising north from the floor
        // to the north wall's inner face with the cellar's rise and tread. It holds its
        // transition's volume on its top two steps.
        private static void AssertStairHoldsItsVolume(Scene scene, string groupName, WorldBoundsDocument place, WorldVolumeDocument stair)
        {
            var steps = Enumerable.Range(1, DevelopmentWorld2Builder.CellarStairSteps)
                .Select(step => RoomPiece(scene, groupName, StairStep + step.ToString("00")).GetComponent<BoxCollider>().bounds)
                .ToArray();
            var wall = DevelopmentWorld2Builder.CellarWallThickness;
            var tread = DevelopmentWorld2Builder.CellarStairTread;
            var foot = place.maximumZ - wall - (steps.Length * tread);
            for (var step = 0; step < steps.Length; step++)
            {
                var bounds = steps[step];
                var name = groupName + " step " + (step + 1);
                Assert.That(bounds.min.x, Is.EqualTo(place.minimumX + wall).Within(0.001f), name);
                Assert.That(bounds.max.x, Is.EqualTo(place.minimumX + wall + DevelopmentWorld2Builder.CellarStairWidth).Within(0.001f), name);
                Assert.That(bounds.min.z, Is.EqualTo(foot + (tread * step)).Within(0.001f), name);
                Assert.That(bounds.max.z, Is.EqualTo(foot + (tread * (step + 1))).Within(0.001f), name);
                Assert.That(bounds.min.y, Is.EqualTo(0f).Within(0.001f), name);
                Assert.That(bounds.max.y, Is.EqualTo(DevelopmentWorld2Builder.CellarStairRise * (step + 1)).Within(0.001f), name);
            }

            var top = steps[steps.Length - 1];
            var belowTop = steps[steps.Length - 2];
            var third = steps[steps.Length - 3];
            Assert.That(top.max.y, Is.LessThanOrEqualTo(DevelopmentWorld2Builder.CellarWallHeight + 0.001f), groupName);
            Assert.That(stair.minimumX, Is.EqualTo(top.min.x).Within(0.001f), groupName);
            Assert.That(stair.maximumX, Is.EqualTo(top.max.x).Within(0.001f), groupName);
            Assert.That(stair.minimumZ, Is.EqualTo(belowTop.min.z).Within(0.001f), groupName);
            Assert.That(stair.maximumZ, Is.EqualTo(top.max.z).Within(0.001f), groupName);
            Assert.That(stair.minimumY, Is.InRange(third.max.y + 0.01f, belowTop.max.y - 0.01f), groupName);
            Assert.That(stair.maximumY, Is.GreaterThanOrEqualTo(top.max.y + 2f), groupName);
        }

        // An object of a cellar's room, found below the room's group, since the models of both
        // rooms name their pieces alike.
        private static GameObject RoomPiece(Scene scene, string groupName, string objectName)
        {
            var group = FindGameObject(scene, groupName);
            Assert.That(group, Is.Not.Null, groupName);
            var piece = group.GetComponentsInChildren<Transform>(true).SingleOrDefault(transform => transform.name == objectName);
            Assert.That(piece, Is.Not.Null, groupName + " has no " + objectName);
            return piece.gameObject;
        }

        // The mine's model: the one instance of its asset below the mine's group.
        private static GameObject MineModel(Scene scene)
        {
            var path = ArtAssetManifests.LoadAsset(DevelopmentWorld2Builder.MineAsset).UnityTargetPath;
            var group = FindGameObject(scene, DevelopmentWorld2Builder.MineGroupName);
            Assert.That(group, Is.Not.Null);
            var models = group.transform.Cast<Transform>()
                .Where(child => PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(child.gameObject) == path)
                .ToArray();
            Assert.That(models, Has.Length.EqualTo(1), path);
            return models[0].gameObject;
        }

        // An object of the mine's model, found below the model.
        private static GameObject MinePiece(Scene scene, string objectName)
        {
            var piece = MineModel(scene).GetComponentsInChildren<Transform>(true).SingleOrDefault(transform => transform.name == objectName);
            Assert.That(piece, Is.Not.Null, "The mine's model has no " + objectName);
            return piece.gameObject;
        }

        // The bounds of the colliders of the named pieces of a cellar's room together.
        private static Bounds RoomPiecesBounds(Scene scene, string groupName, params string[] names)
        {
            return names
                .Select(name => RoomPiece(scene, groupName, name).GetComponent<BoxCollider>().bounds)
                .Aggregate((all, next) =>
                {
                    all.Encapsulate(next);
                    return all;
                });
        }

        // A cellar's room below the Environment root: the room's model as it is imported, on its
        // place's south-west corner and not turned; its colliders together cover exactly its
        // place's rectangle; its drawn floor, wall, and platform pieces are at most 8 m with the
        // room's own materials; and its black skin only shows.
        private static void AssertCellarRoom(Scene scene, string groupName, string asset, string prefix, WorldBoundsDocument place)
        {
            var cellar = FindGameObject(scene, groupName);
            Assert.That(cellar.transform.parent.name, Is.EqualTo("Environment"), groupName);
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(ArtAssetManifests.LoadAsset(asset).UnityTargetPath);
            var models = cellar.GetComponentsInChildren<Transform>(true)
                .Where(transform => PrefabUtility.IsAnyPrefabInstanceRoot(transform.gameObject))
                .ToArray();
            Assert.That(models, Has.Length.EqualTo(1), groupName);
            var model = models[0];
            Assert.That(model.parent, Is.EqualTo(cellar.transform), groupName);
            Assert.That(PrefabUtility.GetCorrespondingObjectFromSource(model.gameObject), Is.EqualTo(source), groupName);
            Assert.That(model.position, Is.EqualTo(new Vector3(place.minimumX, 0f, place.minimumZ)), groupName);
            Assert.That(model.rotation, Is.EqualTo(Quaternion.identity), groupName);

            var colliders = cellar.GetComponentsInChildren<BoxCollider>(true);
            var room = colliders.Select(collider => collider.bounds).Aggregate((all, next) =>
            {
                all.Encapsulate(next);
                return all;
            });
            Assert.That(room.min.x, Is.EqualTo(place.minimumX).Within(0.001f), groupName);
            Assert.That(room.max.x, Is.EqualTo(place.maximumX).Within(0.001f), groupName);
            Assert.That(room.min.z, Is.EqualTo(place.minimumZ).Within(0.001f), groupName);
            Assert.That(room.max.z, Is.EqualTo(place.maximumZ).Within(0.001f), groupName);
            var drawn = model.GetComponentsInChildren<MeshRenderer>(true)
                .Where(renderer => new[] { "Floor_", UndergroundRoomModelImport.WallPrefix, "InnerWall", "Platform" }
                    .Any(part => renderer.name.StartsWith(part, System.StringComparison.Ordinal)))
                .ToArray();
            Assert.That(drawn, Is.Not.Empty, groupName);
            foreach (var renderer in drawn)
            {
                var size = renderer.bounds.size;
                Assert.That(Mathf.Max(size.x, size.z), Is.LessThanOrEqualTo(DevelopmentWorld2Builder.CellarMaximumPiece + 0.001f), renderer.name);
                foreach (var material in renderer.sharedMaterials)
                {
                    Assert.That(AssetDatabase.GetAssetPath(material), Does.StartWith("Assets/Art/Materials/Underground/"), renderer.name);
                }
            }

            var skins = cellar.GetComponentsInChildren<MeshRenderer>(true)
                .Where(renderer => renderer.name.StartsWith(prefix + "Void", System.StringComparison.Ordinal))
                .ToArray();
            foreach (var side in new[] { "North", "South", "West", "East", "Below" })
            {
                Assert.That(skins.Any(skin => skin.name.StartsWith(prefix + "Void" + side, System.StringComparison.Ordinal)), Is.True, prefix + "Void" + side);
            }

            foreach (var renderer in skins)
            {
                Assert.That(renderer.GetComponent<Collider>(), Is.Null, renderer.name);
                Assert.That(AssetDatabase.GetAssetPath(renderer.sharedMaterial), Is.EqualTo(DevelopmentWorldPalette.VoidMaterialPath), renderer.name);
                Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.Off), renderer.name);
                if (!renderer.name.StartsWith(prefix + "VoidBelow", System.StringComparison.Ordinal))
                {
                    // The skins around the walls end at the floor's top, so nothing of them
                    // stands where a wall on the camera's side is not drawn.
                    Assert.That(renderer.bounds.max.y, Is.EqualTo(0f).Within(0.001f), renderer.name);
                }
            }

            AssertOneSidedWalls(cellar, prefix, place);
        }

        // A cellar's outer walls and the black panels of its stair's top are each drawn on their
        // face toward the room only, the east panel on its face away from the stair, and their
        // whole boxes collide. A wall of the model is its Wall_<Name>, which draws, and its child
        // Col_Box_<Name>, whose OneSidedWall names the face; a panel of the builder is one box
        // with its OneSidedWall, its BoxCollider, and a mesh of its face's two triangles, shared
        // per face and kept in the scene. The model's wall inside the upper cellar stands whole.
        private static void AssertOneSidedWalls(GameObject cellar, string prefix, WorldBoundsDocument place)
        {
            var expected = new[]
            {
                (StaticModelParts.BoxPrefix + "North", Vector3.back, true), (StaticModelParts.BoxPrefix + "South", Vector3.forward, true),
                (StaticModelParts.BoxPrefix + "West", Vector3.right, true), (StaticModelParts.BoxPrefix + "East", Vector3.left, true),
                (prefix + "StairEndPanel", Vector3.back, false), (prefix + "StairWestPanel", Vector3.right, false),
                (prefix + "StairEastPanel", Vector3.right, false)
            };
            var walls = cellar.GetComponentsInChildren<OneSidedWall>(true);
            var counted = 0;
            foreach (var (part, face, ofModel) in expected)
            {
                var pieces = walls.Where(wall => wall.name.StartsWith(part, System.StringComparison.Ordinal)).ToArray();
                Assert.That(pieces, Is.Not.Empty, part);
                counted += pieces.Length;
                foreach (var wall in pieces)
                {
                    var worldFace = wall.transform.rotation * wall.Face;
                    Assert.That(Vector3.Dot(worldFace, face), Is.GreaterThan(0.999f), wall.name);
                    var collider = wall.GetComponent<BoxCollider>();
                    Assert.That(collider, Is.Not.Null, wall.name);
                    var box = collider.bounds;
                    Assert.That(box.min.x, Is.GreaterThanOrEqualTo(place.minimumX - 0.001f), wall.name);
                    Assert.That(box.max.x, Is.LessThanOrEqualTo(place.maximumX + 0.001f), wall.name);
                    Assert.That(box.min.z, Is.GreaterThanOrEqualTo(place.minimumZ - 0.001f), wall.name);
                    Assert.That(box.max.z, Is.LessThanOrEqualTo(place.maximumZ + 0.001f), wall.name);

                    // The drawn face lies on the box's side toward the room or, for the east
                    // panel, away from the stair.
                    var roomCenter = new Vector3((place.minimumX + place.maximumX) * 0.5f, box.center.y, (place.minimumZ + place.maximumZ) * 0.5f);
                    Assert.That(Vector3.Dot(roomCenter - box.center, face), Is.GreaterThan(0f), wall.name + " faces away from the room");

                    Transform drawn;
                    if (ofModel)
                    {
                        // The model's wall draws on its parent, which has no collider of its own.
                        drawn = wall.transform.parent;
                        Assert.That(drawn.name, Is.EqualTo(UndergroundRoomModelImport.WallPrefix + wall.name.Substring(StaticModelParts.BoxPrefix.Length)), wall.name);
                        Assert.That(drawn.GetComponent<Collider>(), Is.Null, drawn.name);
                        Assert.That(wall.GetComponent<Renderer>(), Is.Null, wall.name);
                    }
                    else
                    {
                        drawn = wall.transform;
                        Assert.That(collider.center, Is.EqualTo(Vector3.zero), wall.name);
                        Assert.That(collider.size, Is.EqualTo(Vector3.one), wall.name);
                        var panelMesh = wall.GetComponent<MeshFilter>().sharedMesh;
                        Assert.That(panelMesh.name, Is.EqualTo(DevelopmentWorldBuilder.OneSidedFacePrefix + FaceName(face)), wall.name);
                        Assert.That(AssetDatabase.Contains(panelMesh), Is.False, wall.name + " keeps its mesh in the scene");
                        Assert.That(panelMesh.triangles.Length, Is.EqualTo(6), wall.name + " draws two triangles");
                    }

                    Assert.That(drawn.GetComponent<MeshRenderer>(), Is.Not.Null, drawn.name);
                    var mesh = drawn.GetComponent<MeshFilter>().sharedMesh;
                    var triangles = mesh.triangles;
                    Assert.That(triangles, Is.Not.Empty, drawn.name);
                    var vertices = mesh.vertices.Select(vertex => drawn.TransformPoint(vertex)).ToArray();
                    var reach = Vector3.Dot(box.extents, new Vector3(Mathf.Abs(face.x), Mathf.Abs(face.y), Mathf.Abs(face.z)));
                    for (var index = 0; index < triangles.Length; index += 3)
                    {
                        var a = vertices[triangles[index]];
                        var b = vertices[triangles[index + 1]];
                        var c = vertices[triangles[index + 2]];
                        Assert.That(Vector3.Dot(Vector3.Cross(b - a, c - a).normalized, face), Is.GreaterThan(0.999f), drawn.name + " triangle " + (index / 3));
                        foreach (var corner in new[] { a, b, c })
                        {
                            Assert.That(Vector3.Dot(corner - box.center, face), Is.EqualTo(reach).Within(0.001f), drawn.name + " draws off its box's face");
                            Assert.That(box.SqrDistance(corner), Is.LessThan(0.000001f), drawn.name + " draws beyond its box");
                        }
                    }

                    foreach (var normal in mesh.normals)
                    {
                        Assert.That(Vector3.Dot(drawn.TransformDirection(normal).normalized, face), Is.GreaterThan(0.999f), drawn.name);
                    }
                }
            }

            Assert.That(walls.Length, Is.EqualTo(counted), "Only the outer walls and the stair's panels are one-sided.");
            foreach (var inner in cellar.GetComponentsInChildren<BoxCollider>(true)
                         .Where(collider => collider.name.StartsWith(StaticModelParts.BoxPrefix + "InnerWall", System.StringComparison.Ordinal)))
            {
                // It draws toward both sides, so it hides what is behind it.
                Assert.That(inner.GetComponent<OneSidedWall>(), Is.Null, inner.name);
                var drawn = inner.transform.parent;
                var normals = drawn.GetComponent<MeshFilter>().sharedMesh.normals.Select(normal => drawn.TransformDirection(normal).normalized).ToArray();
                Assert.That(normals.Any(normal => normal.x > 0.999f) && normals.Any(normal => normal.x < -0.999f), Is.True, drawn.name + " stands whole");
            }
        }

        private static string FaceName(Vector3 face)
        {
            return face == Vector3.right ? "PosX" : face == Vector3.left ? "NegX" : face == Vector3.forward ? "PosZ" : "NegZ";
        }

        // The scene's places are the manifest's, field by field, on Gameplay/Places without a
        // collider, and every transition end names the look and the click area of its opening.
        [TestCase(DevelopmentWorld1ScenePath, "development-world-1")]
        [TestCase(DevelopmentWorld2ScenePath, "development-world-2")]
        public void TheScenesPlacesAreTheManifestsWithAnOpeningForEveryEnd(string scenePath, string worldId)
        {
            var manifest = DevelopmentWorldBuilder.LoadManifest(worldId);
            WithScene(scenePath, scene =>
            {
                var authoring = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<WorldPlacesAuthoring>(true))
                    .Single();
                Assert.That(authoring.name, Is.EqualTo("Places"));
                Assert.That(authoring.transform.parent, Is.EqualTo(FindGameObject(scene, "Gameplay").transform));
                Assert.That(authoring.GetComponentsInChildren<Collider>(true), Is.Empty);
                Assert.That(authoring.TryValidate(out var error), Is.True, error);

                Assert.That(authoring.PlaceCount, Is.EqualTo(manifest.places.Length));
                for (var index = 0; index < manifest.places.Length; index++)
                {
                    Assert.That(JsonUtility.ToJson(authoring.Place(index)), Is.EqualTo(JsonUtility.ToJson(manifest.places[index])), manifest.places[index].id);
                }

                Assert.That(authoring.TransitionCount, Is.EqualTo(manifest.transitions.Length));
                for (var index = 0; index < manifest.transitions.Length; index++)
                {
                    Assert.That(JsonUtility.ToJson(authoring.Transition(index)), Is.EqualTo(JsonUtility.ToJson(manifest.transitions[index])), manifest.transitions[index].id);
                    for (var end = 0; end < WorldPlaces.TransitionEndCount; end++)
                    {
                        Assert.That(authoring.OpeningKind(index, end), Is.Not.EqualTo(TransitionOpeningKind.None), manifest.transitions[index].id + " end " + end);
                    }
                }

                if (worldId == DevelopmentWorld2Builder.WorldId)
                {
                    var cellar = authoring.TransitionIndex(DevelopmentWorld2Builder.CellarTransitionId);
                    Assert.That(authoring.OpeningKind(cellar, 0), Is.EqualTo(TransitionOpeningKind.StairsDown));
                    Assert.That(authoring.OpeningKind(cellar, 1), Is.EqualTo(TransitionOpeningKind.StairsUp));
                    var stair = authoring.TransitionIndex(DevelopmentWorld2Builder.CellarStairTransitionId);
                    Assert.That(authoring.OpeningKind(stair, 0), Is.EqualTo(TransitionOpeningKind.StairsDown));
                    Assert.That(authoring.OpeningKind(stair, 1), Is.EqualTo(TransitionOpeningKind.StairsUp));

                    // Each click area covers the pieces of its opening: the keep's cellar stair's
                    // steps, sill, the curbs on its open side and at its far end, and the dark
                    // below that curb, to above the curbs; each stair up from the floor to above
                    // its top step; and the stairwell's steps, curbs, and black sides to above the
                    // curbs.
                    var clearance = DevelopmentWorld2Builder.OpeningAreaClearance;
                    var cellarPrefix = DevelopmentWorld2Builder.CellarPrefix;
                    var lowerPrefix = DevelopmentWorld2Builder.LowerCellarPrefix;
                    var keepStair = Enumerable.Range(1, DevelopmentWorld2Builder.KeepCellarSteps).Select(step => "Step" + step.ToString("00"))
                        .Concat(new[] { "Sill", "CurbEast", "CurbSouth" })
                        .Select(piece => KeepCellarPrefix + piece)
                        .Append("CellarEntryDark")
                        .ToArray();
                    AssertArea(authoring.OpeningArea(cellar, 0), PiecesBounds(scene, keepStair), 0f, clearance, "keep's cellar stair");
                    // The steps and curbs are the model's, the panels and the black sides the
                    // builder's, all below the room's group.
                    var stairSteps = Enumerable.Range(1, DevelopmentWorld2Builder.CellarStairSteps).Select(step => StairStep + step.ToString("00")).ToArray();
                    var panels = new[] { "StairEndPanel", "StairWestPanel", "StairEastPanel" };
                    AssertArea(authoring.OpeningArea(cellar, 1),
                        RoomPiecesBounds(scene, DevelopmentWorld2Builder.CellarGroupName, stairSteps.Concat(panels.Select(piece => cellarPrefix + piece)).ToArray()),
                        0f, clearance, "upper stair");
                    AssertArea(authoring.OpeningArea(stair, 1),
                        RoomPiecesBounds(scene, DevelopmentWorld2Builder.LowerCellarGroupName, stairSteps.Concat(panels.Select(piece => lowerPrefix + piece)).ToArray()),
                        0f, clearance, "lower stair");
                    var well = Enumerable.Range(1, DevelopmentWorld2Builder.StairwellSteps)
                        .Select(step => StairDownStep + step.ToString("00"))
                        .Concat(new[] { StairwellCurbWest, StairwellCurbSouth })
                        .Concat(new[] { "VoidWest", "VoidEast", "VoidSouth", "VoidNorth", "VoidBottom" }.Select(piece => cellarPrefix + "Stairwell" + piece))
                        .ToArray();
                    AssertArea(authoring.OpeningArea(stair, 0), RoomPiecesBounds(scene, DevelopmentWorld2Builder.CellarGroupName, well), 0f, clearance, "stairwell");

                    // The mine: its mouth in the quarry and the frame of its entry, the shaft's
                    // foot with its ladder, and the shaft's top. A framed opening's area covers its
                    // black panel and cheeks, its posts and lintel, and its floor, from below the
                    // floor to above the frame; inside the mine the posts are the model's
                    // colliders, and the lintel lies between them under the panel's top. The
                    // shaft's top covers its curb, its sill, and the ladder's top, from below the
                    // ground to above the ladder.
                    var mouth = authoring.TransitionIndex(DevelopmentWorld2Builder.MineMouthTransitionId);
                    Assert.That(authoring.OpeningKind(mouth, 0), Is.EqualTo(TransitionOpeningKind.MineEntrance));
                    Assert.That(authoring.OpeningKind(mouth, 1), Is.EqualTo(TransitionOpeningKind.MineExit));
                    var shaft = authoring.TransitionIndex(DevelopmentWorld2Builder.MineShaftTransitionId);
                    Assert.That(authoring.OpeningKind(shaft, 0), Is.EqualTo(TransitionOpeningKind.LadderUp));
                    Assert.That(authoring.OpeningKind(shaft, 1), Is.EqualTo(TransitionOpeningKind.LadderDown));
                    var frame = new[] { "Panel", "CheekLeft", "CheekRight", "PostLeft", "PostRight", "Lintel", "Floor" };
                    AssertArea(authoring.OpeningArea(mouth, 0),
                        RendererBounds(scene, frame.Select(piece => DevelopmentWorld2Builder.MineMouthPrefix + piece).ToArray()),
                        clearance, clearance, "mine mouth");
                    var dark = new[] { "Panel", "CheekLeft", "CheekRight", "Floor" };
                    foreach (var (end, prefix, model) in new[]
                             {
                                 (authoring.OpeningArea(mouth, 1), DevelopmentWorld2Builder.MineEntryPrefix, "Entry"),
                                 (authoring.OpeningArea(shaft, 0), DevelopmentWorld2Builder.MineShaftPrefix, "Shaft")
                             })
                    {
                        var pieces = RendererBounds(scene, dark.Select(piece => prefix + piece).ToArray());
                        pieces.Encapsulate(MinePiece(scene, "Col_Box_" + model + "PostLeft").GetComponent<BoxCollider>().bounds);
                        pieces.Encapsulate(MinePiece(scene, "Col_Box_" + model + "PostRight").GetComponent<BoxCollider>().bounds);
                        AssertArea(end, pieces, clearance, clearance, prefix);
                    }
                    AssertArea(authoring.OpeningArea(shaft, 1),
                        RendererBounds(scene, new[] { "CurbWest", "CurbSouth", "CurbEast", "Sill", "LadderRailWest", "LadderRailEast" }
                            .Select(piece => DevelopmentWorld2Builder.MineShaftTopPrefix + piece).ToArray()),
                        clearance, clearance, "shaft's top");

                    // Underground, a frame's panel and cheeks are drawn toward its niche only, so
                    // they hide nothing while the camera is behind the opening. The mouth in
                    // daylight stands whole inside its rock casing.
                    var sides = new[] { "Panel", "CheekLeft", "CheekRight" };
                    foreach (var prefix in new[] { DevelopmentWorld2Builder.MineEntryPrefix, DevelopmentWorld2Builder.MineShaftPrefix })
                    {
                        var niche = FindGameObject(scene, prefix + "Floor").GetComponent<Renderer>().bounds.center;
                        foreach (var piece in sides)
                        {
                            var wall = FindGameObject(scene, prefix + piece).GetComponent<OneSidedWall>();
                            Assert.That(wall, Is.Not.Null, prefix + piece);
                            var toNiche = niche - wall.GetComponent<BoxCollider>().bounds.center;
                            toNiche.y = 0f;
                            Assert.That(Vector3.Dot(wall.transform.rotation * wall.Face, toNiche.normalized), Is.GreaterThan(0.5f), prefix + piece);
                        }
                    }

                    foreach (var piece in sides)
                    {
                        Assert.That(FindGameObject(scene, DevelopmentWorld2Builder.MineMouthPrefix + piece).GetComponent<OneSidedWall>(), Is.Null, piece);
                    }

                    // Inside the mine the timber is the model's alone.
                    foreach (var piece in new[] { "PostLeft", "PostRight", "Lintel", "LadderRailLeft" })
                    {
                        Assert.That(FindGameObject(scene, DevelopmentWorld2Builder.MineEntryPrefix + piece), Is.Null, piece);
                        Assert.That(FindGameObject(scene, DevelopmentWorld2Builder.MineShaftPrefix + piece), Is.Null, piece);
                    }
                }

                // No two ends' click areas overlap.
                for (var first = 0; first < manifest.transitions.Length * WorldPlaces.TransitionEndCount; first++)
                {
                    for (var second = first + 1; second < manifest.transitions.Length * WorldPlaces.TransitionEndCount; second++)
                    {
                        var firstArea = authoring.OpeningArea(first / WorldPlaces.TransitionEndCount, first % WorldPlaces.TransitionEndCount);
                        var secondArea = authoring.OpeningArea(second / WorldPlaces.TransitionEndCount, second % WorldPlaces.TransitionEndCount);
                        Assert.That(firstArea.Intersects(secondArea), Is.False, "opening " + first + " and opening " + second);
                    }
                }
            });
        }

        // The bounds of the colliders of the named pieces together.
        // The World's ground, the Environment root's child named Ground: the bounds of its one box
        // or of the pieces around a hole together. Found below the root, since a building may have
        // a storey of the same name.
        private static Bounds GroundBounds(GameObject environment)
        {
            var ground = environment.transform.Find(DevelopmentWorldBuilder.GroundName);
            Assert.That(ground, Is.Not.Null);
            return ground.GetComponentsInChildren<BoxCollider>(true)
                .Select(collider => collider.bounds)
                .Aggregate((all, next) =>
                {
                    all.Encapsulate(next);
                    return all;
                });
        }

        private static Bounds PiecesBounds(Scene scene, params string[] names)
        {
            return names
                .Select(name => FindGameObject(scene, name).GetComponent<BoxCollider>().bounds)
                .Aggregate((all, next) =>
                {
                    all.Encapsulate(next);
                    return all;
                });
        }

        // The bounds of the renderers of the named pieces together, colliders or not.
        private static Bounds RendererBounds(Scene scene, params string[] names)
        {
            return names
                .Select(name => FindGameObject(scene, name).GetComponent<Renderer>().bounds)
                .Aggregate((all, next) =>
                {
                    all.Encapsulate(next);
                    return all;
                });
        }

        // An opening's click area is its pieces' bounds, reaching the given heights below their
        // bottom and above their top.
        private static void AssertArea(Bounds area, Bounds pieces, float below, float above, string opening)
        {
            Assert.That(area.min.x, Is.EqualTo(pieces.min.x).Within(0.001f), opening);
            Assert.That(area.max.x, Is.EqualTo(pieces.max.x).Within(0.001f), opening);
            Assert.That(area.min.z, Is.EqualTo(pieces.min.z).Within(0.001f), opening);
            Assert.That(area.max.z, Is.EqualTo(pieces.max.z).Within(0.001f), opening);
            Assert.That(area.min.y, Is.EqualTo(pieces.min.y - below).Within(0.001f), opening);
            Assert.That(area.max.y, Is.EqualTo(pieces.max.y + above).Within(0.001f), opening);
        }

        // A building that does not validate never opens, and the cutaway switches the
        // colliders of hidden parts and takes the space they fill from their boxes, so a storey
        // collides only with enabled solid boxes or non-convex meshes. A non-convex mesh's box
        // fills its openings, so whether a storey covers the character comes from its collider
        // triangles instead; EveryStoreyHasTheTrianglesOfItsOwnMeshColliders checks them.
        [TestCase(DevelopmentWorld1ScenePath)]
        [TestCase(DevelopmentWorld2ScenePath)]
        public void EveryBuildingThatOpensValidatesAndCollidesWithBoxes(string scenePath)
        {
            WithScene(scenePath, scene =>
            {
                foreach (var building in scene.GetRootGameObjects()
                             .SelectMany(root => root.GetComponentsInChildren<BuildingCutaway>(true)))
                {
                    Assert.That(building.TryValidate(out var error), Is.True, building.name + ": " + error);
                    foreach (var storey in building.Storeys)
                    {
                        foreach (var collider in storey.Root.GetComponentsInChildren<Collider>(true))
                        {
                            var name = building.name + "/" + collider.name;
                            Assert.That(
                                collider is BoxCollider || (collider is MeshCollider mesh && !mesh.convex),
                                Is.True,
                                name + " is neither a box nor a non-convex mesh");
                            Assert.That(collider.enabled, Is.True, name);
                            Assert.That(collider.isTrigger, Is.False, name);
                        }

                        // A cut wall keeps a base beside its cut root: boxes in a group of the
                        // wall's name, or the wall object itself, drawn, with the cut root as its
                        // child. An outer wall faces out of its storey, so a point just behind its
                        // outer face lies in the storey's footprint; a taller part's wall may face
                        // a lower part's roof, which that footprint covers too.
                        foreach (var wall in storey.Walls)
                        {
                            var name = building.name + "/" + wall.CutRoot.parent.name;
                            if (wall.Exterior)
                            {
                                var inward = wall.OutsidePoint - (wall.OutwardNormal * 0.05f);
                                Assert.That(BuildingCutawayRules.FootprintContains(storey.Footprint, new Vector2(inward.x, inward.z)), Is.True, name);
                            }

                            Assert.That(
                                wall.CutRoot.parent.GetComponentsInChildren<Collider>(true).Cast<Component>()
                                    .Concat(wall.CutRoot.parent.GetComponentsInChildren<Renderer>(true))
                                    .Any(part => !part.transform.IsChildOf(wall.CutRoot)),
                                Is.True,
                                name);
                        }
                    }
                }
            });
        }

        // A collider's mesh is not readable at runtime, so a storey carries the triangles of its
        // own mesh colliders, and the cutaway tests with them whether the storey would cover the
        // character. In every building of a World they match the meshes that collide there, so a
        // building with stale triangles fails, and a storey without mesh colliders has none.
        [TestCase(DevelopmentWorld1ScenePath)]
        [TestCase(DevelopmentWorld2ScenePath)]
        public void EveryStoreyHasTheTrianglesOfItsOwnMeshColliders(string scenePath)
        {
            WithScene(scenePath, scene =>
            {
                foreach (var building in scene.GetRootGameObjects()
                             .SelectMany(root => root.GetComponentsInChildren<BuildingCutaway>(true)))
                {
                    foreach (var storey in building.Storeys)
                    {
                        BuildingModelImportTests.AssertColliderTriangles(building, storey, building.name + "/" + storey.Root.name);
                    }
                }
            });
        }

        [Test]
        public void DevelopmentWorldTwoHasBuildingsThatOpen()
        {
            WithScene(DevelopmentWorld2ScenePath, scene =>
            {
                Assert.That(
                    scene.GetRootGameObjects()
                        .SelectMany(root => root.GetComponentsInChildren<BuildingCutaway>(true))
                        .Select(building => building.name),
                    Is.EquivalentTo(new[] { "TestHouse", "OpenHouse", "Arcade", "PilotKeep" }));

                // The keep is its imported model, placed whole, so its colliders and its
                // cutaway are the model's; BuildingModelImportTests holds the model itself.
                var keep = FindGameObject(scene, "PilotKeep");
                Assert.That(PrefabUtility.IsPartOfPrefabInstance(keep), Is.True);
                Assert.That(
                    AssetDatabase.GetAssetPath(PrefabUtility.GetCorrespondingObjectFromSource(keep)),
                    Is.EqualTo(ArtAssetManifests.LoadAsset(DevelopmentWorld2Builder.KeepAsset).UnityTargetPath));
                Assert.That(PrefabUtility.GetObjectOverrides(keep).Where(change => !(change.instanceObject is GameObject)), Is.Empty);
                Assert.That(PrefabUtility.GetAddedComponents(keep), Is.Empty);
                Assert.That(PrefabUtility.GetRemovedComponents(keep), Is.Empty);
                Assert.That(keep.transform.localPosition, Is.EqualTo(DevelopmentWorld2Builder.KeepOrigin));
                Assert.That(keep.transform.localEulerAngles.y, Is.EqualTo(DevelopmentWorld2Builder.KeepYaw).Within(0.001f));
                Assert.That(keep.GetComponentsInChildren<Transform>(true).All(part => part.gameObject.isStatic), Is.True);

                var house = FindGameObject(scene, "TestHouse").GetComponent<BuildingCutaway>();
                Assert.That(house.Storeys.Select(storey => storey.Root.name), Is.EqualTo(new[] { "GroundStorey", "UpperStorey", "Roof" }));
                Assert.That(house.Storeys.Select(storey => storey.FloorHeight), Is.EqualTo(new[] { 0f, 3.3f, 6.6f }));
                Assert.That(house.Storeys.Select(storey => storey.Walls.Length), Is.EqualTo(new[] { 5, 4, 0 }));
                Assert.That(house.Storeys.SelectMany(storey => storey.Walls).All(wall => wall.CutRoot.name == "Upper"), Is.True);
                Assert.That(
                    house.Storeys.SelectMany(storey => storey.Walls).Select(wall => wall.Exterior),
                    Is.EqualTo(new[] { true, true, true, true, false, true, true, true, true }));
                Assert.That(house.Storeys.Select(storey => storey.Footprint.Length), Is.All.EqualTo(6));

                var openHouse = FindGameObject(scene, "OpenHouse").GetComponent<BuildingCutaway>();
                Assert.That(openHouse.Storeys.Select(storey => storey.Walls.Length), Is.EqualTo(new[] { 4, 0 }));
                var arcade = FindGameObject(scene, "Arcade").GetComponent<BuildingCutaway>();
                Assert.That(arcade.Storeys.Select(storey => storey.Walls.Length), Is.EqualTo(new[] { 0, 0 }));
            });
        }
        [Test]
        public void ProjectRendersWithUrpOnEveryQualityLevel()
        {
            Assert.That(GraphicsSettings.defaultRenderPipeline, Is.Not.Null);
            Assert.That(
                GraphicsSettings.defaultRenderPipeline.GetType().Name,
                Is.EqualTo("UniversalRenderPipelineAsset"));
            for (var level = 0; level < QualitySettings.names.Length; level++)
            {
                var levelPipeline = QualitySettings.GetRenderPipelineAssetAt(level);
                Assert.That(levelPipeline, Is.Not.Null, QualitySettings.names[level]);
                Assert.That(
                    levelPipeline.GetType().Name,
                    Is.EqualTo("UniversalRenderPipelineAsset"),
                    QualitySettings.names[level]);

                // The water shader reads the depth and the color behind its surface.
                var settings = new SerializedObject(levelPipeline);
                Assert.That(settings.FindProperty("m_RequireDepthTexture").boolValue, Is.True, QualitySettings.names[level]);
                Assert.That(settings.FindProperty("m_RequireOpaqueTexture").boolValue, Is.True, QualitySettings.names[level]);

                // Only the water feature draws the water surfaces, so every renderer needs it.
                var renderers = settings.FindProperty("m_RendererDataList");
                Assert.That(renderers.arraySize, Is.GreaterThan(0), QualitySettings.names[level]);
                for (var index = 0; index < renderers.arraySize; index++)
                {
                    var renderer = renderers.GetArrayElementAtIndex(index).objectReferenceValue;
                    var features = new SerializedObject(renderer).FindProperty("m_RendererFeatures");
                    var water = Enumerable.Range(0, features.arraySize)
                        .Select(feature => features.GetArrayElementAtIndex(feature).objectReferenceValue)
                        .OfType<WaterRendererFeature>()
                        .ToArray();
                    Assert.That(water, Has.Length.EqualTo(1), renderer.name);
                    Assert.That(water[0].isActive, Is.True, renderer.name);
                }
            }
        }

        // One cascade over the whole shadow distance gives shadow texels of ten centimeters and
        // more, and without soft shadows every texel shows as a block on the ground.
        [Test]
        public void EveryQualityLevelDrawsTheSunsShadowSoftAndInCascades()
        {
            for (var level = 0; level < QualitySettings.names.Length; level++)
            {
                var pipeline = (UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset)
                    QualitySettings.GetRenderPipelineAssetAt(level);
                Assert.That(pipeline.supportsMainLightShadows, Is.True, QualitySettings.names[level]);
                Assert.That(pipeline.supportsSoftShadows, Is.True, QualitySettings.names[level]);
                Assert.That(pipeline.shadowCascadeCount, Is.GreaterThan(1), QualitySettings.names[level]);
            }
        }

        // A soft shadow quality of the sun's own would override the quality level's.
        [TestCase(DevelopmentWorld1ScenePath)]
        [TestCase(DevelopmentWorld2ScenePath)]
        public void TheWorldsSunTakesItsSoftShadowQualityFromThePipeline(string scenePath)
        {
            WithScene(scenePath, scene =>
            {
                var suns = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Light>(true))
                    .Where(light => light.type == LightType.Directional)
                    .ToArray();
                Assert.That(suns, Is.Not.Empty);
                foreach (var sun in suns)
                {
                    Assert.That(sun.shadows, Is.EqualTo(LightShadows.Soft), sun.name);
                    var lightData = sun.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalLightData>();
                    Assert.That(lightData, Is.Not.Null, sun.name);
                    Assert.That(
                        lightData.softShadowQuality,
                        Is.EqualTo(UnityEngine.Rendering.Universal.SoftShadowQuality.UsePipelineSettings),
                        sun.name);
                }
            });
        }

        // BodyShadowScheduler follows the scene's Sun Source, so a World scene names its sun. The
        // scene is made active for the read, since RenderSettings are those of the active scene.
        [TestCase(DevelopmentWorld1ScenePath)]
        [TestCase(DevelopmentWorld2ScenePath)]
        public void TheWorldsSunSourceIsItsDirectionalLightThatCastsShadows(string scenePath)
        {
            WithScene(scenePath, scene =>
            {
                var suns = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Light>(true))
                    .Where(light => light.type == LightType.Directional && light.shadows != LightShadows.None)
                    .ToArray();
                Assert.That(suns, Has.Length.EqualTo(1));
                var active = SceneManager.GetActiveScene();
                SceneManager.SetActiveScene(scene);
                try
                {
                    Assert.That(RenderSettings.sun, Is.SameAs(suns[0]));
                }
                finally
                {
                    if (active.IsValid() && active.isLoaded)
                    {
                        SceneManager.SetActiveScene(active);
                    }
                }
            });
        }

        [Test]
        public void EveryAuthoredActorArchetypeHasAPresentationPrefab()
        {
            var registry = AssetDatabase.LoadAssetAtPath<WorldActorPresentationRegistry>(
                ClientAddresses.ContentRoot + ClientAddresses.WorldActorPresentationRegistry);
            Assert.That(registry, Is.Not.Null);
            var workspace = new WorldActorEditorService(WorldActorEditorPaths.CreateDefault()).Load();
            var compiled = workspace.Compile();

            Assert.That(compiled.Catalog.Actors, Is.Not.Empty);
            foreach (var actor in compiled.Catalog.Actors)
            {
                Assert.That(
                    registry.TryResolve(actor.PresentationArchetypeId, out var reference),
                    Is.True,
                    actor.PresentationArchetypeId);
                var prefab = reference.editorAsset;
                Assert.That(prefab, Is.Not.Null, actor.PresentationArchetypeId);
                // The prefab folder is an Addressables folder entry, so the reference loads.
                Assert.That(
                    AssetDatabase.GetAssetPath(prefab),
                    Does.StartWith(ClientAddressablesLayout.WorldActorPrefabFolder + "/"),
                    actor.PresentationArchetypeId);
                // Presentation never takes part in physics or pointer raycasts.
                Assert.That(
                    prefab.GetComponentsInChildren<Collider>(true),
                    Is.Empty,
                    actor.PresentationArchetypeId);
            }
        }

        [Test]
        public void EveryResourceNodePrefabHasAvailableAndDepletedModels()
        {
            var registry = AssetDatabase.LoadAssetAtPath<WorldActorPresentationRegistry>(
                ClientAddresses.ContentRoot + ClientAddresses.WorldActorPresentationRegistry);
            var workspace = new WorldActorEditorService(WorldActorEditorPaths.CreateDefault()).Load();
            var resourceNodes = workspace.Compile()
                .Catalog.Actors
                .Where(actor => actor.Kind == WorldActorKindIds.ResourceNode)
                .ToArray();

            Assert.That(resourceNodes, Is.Not.Empty);
            foreach (var actor in resourceNodes)
            {
                Assert.That(registry.TryResolve(actor.PresentationArchetypeId, out var reference), Is.True);
                var prefab = reference.editorAsset;
                // ResourceNodeView switches these direct children when the node depletes.
                foreach (var childName in new[]
                         {
                             ResourceNodeView.AvailableModelName,
                             ResourceNodeView.DepletedModelName
                         })
                {
                    var child = prefab.transform.Find(childName);
                    Assert.That(child, Is.Not.Null, actor.PresentationArchetypeId + " " + childName);
                    Assert.That(
                        child.GetComponentsInChildren<Renderer>(true),
                        Is.Not.Empty,
                        actor.PresentationArchetypeId + " " + childName);
                }
            }
        }

        [TestCase("Resource_IronVein")]
        [TestCase("Resource_OakTree")]
        public void ResourceNodePresentationIsAVariantOfTheExportedModel(string name)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                ClientAddressablesLayout.WorldActorPrefabFolder + "/" + name + ".prefab");

            Assert.That(prefab, Is.Not.Null);
            Assert.That(PrefabUtility.GetPrefabAssetType(prefab), Is.EqualTo(PrefabAssetType.Variant));
            Assert.That(
                AssetDatabase.GetAssetPath(PrefabUtility.GetCorrespondingObjectFromOriginalSource(prefab)),
                Is.EqualTo(ArtModelImportRules.ModelFolder + "/WorldActors/" + name + ".fbx"));
        }

        // Every material is saved in the form its shader's Inspector keeps, so selecting one
        // never changes its file: URP Lit derives the legacy _Color from _BaseColor when it
        // validates a material, with slightly different floats than a script writes.
        [Test]
        public void EveryProjectMaterialIsInTheFormItsInspectorKeeps()
        {
            var changed = new List<string>();
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets" }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var material = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (material == null || !path.EndsWith(".mat"))
                {
                    continue;
                }

                var copy = new Material(material);
                try
                {
                    var saved = EditorJsonUtility.ToJson(copy);
                    DevelopmentWorldPalette.ValidateAsTheInspectorDoes(copy);
                    if (EditorJsonUtility.ToJson(copy) != saved)
                    {
                        changed.Add(path);
                    }
                }
                finally
                {
                    Object.DestroyImmediate(copy);
                }
            }

            Assert.That(changed, Is.Empty);
        }

        // URP Lit everywhere, except the body materials that paint layers paint over, which use
        // the skin shader, URP Lit with paint layers, the building cutaway's fade variants, on its
        // fade shader, the Debug menu's line material, which is
        // URP Unlit so its lines keep their colors in any light, the materials inside
        // TextMesh Pro font assets, which use its shaders, and the built-in material of a font
        // file.
        [Test]
        public void EveryProjectMaterialUsesTheUrpShaderOfItsKind()
        {
            // URP Lit, or its copies for painted skin and for garments.
            var painted = ArtAssetManifests.PaintedMaterialNames();
            var garments = ArtAssetManifests.GarmentMaterialNames();
            var debugLines = AssetDatabase.GetAssetPath(
                AssetDatabase.LoadAssetAtPath<ClientConfig>("Assets/Content/Config/ClientConfig.asset").DebugLineMaterial);
            Assert.That(debugLines, Is.Not.Empty);
            var materialGuids = AssetDatabase.FindAssets("t:Material", new[] { "Assets" });
            Assert.That(materialGuids, Is.Not.Empty);
            foreach (var materialGuid in materialGuids)
            {
                var path = AssetDatabase.GUIDToAssetPath(materialGuid);
                var material = AssetDatabase.LoadAssetAtPath<Material>(path);
                Assert.That(material, Is.Not.Null, path);
                Assert.That(material.shader, Is.Not.Null, path);
                if (path == debugLines)
                {
                    Assert.That(material.shader.name, Is.EqualTo("Universal Render Pipeline/Unlit"), path);
                    continue;
                }

                // TextMesh Pro's own Essential Resources, including the font file's built-in
                // material, are not project art.
                if (path.StartsWith("Assets/TextMesh Pro/", System.StringComparison.Ordinal))
                {
                    continue;
                }

                if (AssetDatabase.LoadMainAssetAtPath(path) is TMP_FontAsset)
                {
                    Assert.That(material.shader.name, Does.StartWith("TextMeshPro/"), path);
                    continue;
                }

                // A font file's built-in material is for legacy text, which the client never
                // draws; the TextMesh Pro assets made from the file draw its text.
                if (AssetDatabase.LoadMainAssetAtPath(path) is Font)
                {
                    Assert.That(material.shader.name, Is.EqualTo("GUI/Text Shader"), path);
                    continue;
                }

                // The water surfaces and the waterfall use the water shaders, and the wakes
                // URP's unlit particle shader.
                if (path.StartsWith(WaterAssets.Directory + "/", System.StringComparison.Ordinal))
                {
                    Assert.That(
                        material.shader.name,
                        Is.EqualTo(path == WaterAssets.WaterfallMaterialPath
                            ? WaterAssets.WaterfallShaderName
                            : path == WaterAssets.RingMaterialPath || path == WaterAssets.SprayMaterialPath
                                ? WaterAssets.ParticleShaderName
                                : WaterAssets.ShaderName),
                        path);
                    continue;
                }

                // The cutaway's fade variants exist for their shader variants in a build.
                if (path.StartsWith(BuildingCutawayFadeVariants.Folder + "/", System.StringComparison.Ordinal))
                {
                    Assert.That(material.shader, Is.SameAs(AssetDatabase.LoadAssetAtPath<Shader>(BuildingCutawayControllerTests.FadeShaderPath)), path);
                    continue;
                }

                // The void around underground rooms is black in any light, so the development
                // Worlds' void material is URP Unlit.
                if (path == DevelopmentWorldPalette.VoidMaterialPath)
                {
                    Assert.That(material.shader.name, Is.EqualTo(DevelopmentWorldPalette.UnlitShaderName), path);
                    continue;
                }

                Assert.That(
                    material.shader.name,
                    Is.EqualTo(garments.Contains(material.name)
                        ? ArtMaterialCreator.GarmentShader
                        : painted.Contains(material.name) ? ArtMaterialCreator.SkinShader : ArtMaterialCreator.LitShader),
                    path);
            }
        }

        // The builders create the shared palette, so a material that no development World
        // uses any more is stale.
        [Test]
        public void EveryDevelopmentWorldMaterialIsUsedByADevelopmentWorld()
        {
            var used = AssetDatabase.GetDependencies(
                new[] { DevelopmentWorld1ScenePath, DevelopmentWorld2ScenePath },
                true);
            var materials = AssetDatabase.FindAssets("t:Material", new[] { DevelopmentWorldPalette.MaterialDirectory })
                .Select(AssetDatabase.GUIDToAssetPath)
                .ToArray();

            Assert.That(materials, Is.Not.Empty);
            foreach (var material in materials)
            {
                Assert.That(used, Does.Contain(material));
            }
        }

        // The checked-in bake must be current: it holds exactly the scene's boxes, terrain
        // cells, and mesh triangles, in every chunk the ground covers, and one box per placed
        // resource node, which blocks movement but not sight.
        [TestCase(DevelopmentWorld1ScenePath, "development-world-1")]
        [TestCase(DevelopmentWorld2ScenePath, "development-world-2")]
        public void BakedWorldCollisionMatchesItsScene(string scenePath, string worldId)
        {
            Assert.That(
                UnityWorldCollisionLoader.TryLoad(worldId, out var collisionWorld, out var error),
                Is.True,
                error);
            var manifest = DevelopmentWorldBuilder.LoadManifest(worldId);
            WithScene(scenePath, scene =>
            {
                var environment = FindGameObject(scene, "Environment");
                var ground = GroundBounds(environment);

                // The chunks the surface's ground covers, and on top those of every underground
                // place that its collision reaches: a built room fills its rectangle, and a
                // terrain room reaches the chunks of its boxes and its cells that are no holes.
                var chunkSize = DevelopmentWorldBuilder.ChunkSize;
                var chunks = ChunksOf(ground.min.x, ground.max.x, ground.min.z, ground.max.z, chunkSize);
                foreach (var place in manifest.places.Where(place => place.kind == WorldPlaceKinds.Underground))
                {
                    chunks += UndergroundChunks(environment, place.bounds, chunkSize);
                }

                Assert.That(collisionWorld.ChunkCount, Is.EqualTo(chunks));
                var everything = new CollisionAabb(
                    new SimulationVector3(manifest.bounds.minimumX - 8f, -10f, manifest.bounds.minimumZ - 8f),
                    new SimulationVector3(manifest.bounds.maximumX + 8f, 64f, manifest.bounds.maximumZ + 8f));

                var expectedTriangles = environment.GetComponentsInChildren<MeshCollider>(true)
                    .Sum(mesh => mesh.sharedMesh.triangles.Length / 3);
                foreach (var terrain in environment.GetComponentsInChildren<TerrainCollider>(true))
                {
                    var data = terrain.terrainData;
                    var cells = data.heightmapResolution - 1;
                    var holes = data.GetHoles(0, 0, cells, cells);
                    var solidCells = holes.Cast<bool>().Count(solid => solid);
                    expectedTriangles += solidCells * 2;
                }

                var buffer = new CollisionQueryBuffer();
                collisionWorld.QueryShapes(everything, CollisionLayers.CharacterMovement, buffer);
                var resourceNodes = WorldCollisionBaker.ResourceNodeBoxes(worldId);
                Assert.That(resourceNodes, Is.Not.Empty);
                Assert.That(
                    buffer.Shapes.OfType<CollisionBox>().Count(),
                    Is.EqualTo(environment.GetComponentsInChildren<BoxCollider>(true).Length + resourceNodes.Length));
                Assert.That(
                    buffer.Shapes.OfType<CollisionTriangle>()
                        .Count(triangle => (triangle.LayerMask & CollisionLayers.DeepWaterEdge) == 0),
                    Is.EqualTo(expectedTriangles));

                // Every water body's surface is baked, and water always has deep water edges here.
                var bodies = environment.GetComponentsInChildren<WaterBody>(true);
                var water = new CollisionQueryBuffer();
                collisionWorld.QueryShapes(everything, CollisionLayers.Water, water);
                Assert.That(
                    water.Shapes.OfType<CollisionWaterSurface>().Count(),
                    Is.EqualTo(bodies.Sum(body => body.Surface.triangles.Length / 3)));
                Assert.That(
                    buffer.Shapes.Any(shape => (shape.LayerMask & CollisionLayers.DeepWaterEdge) != 0),
                    Is.EqualTo(bodies.Length > 0));
                foreach (var node in resourceNodes)
                {
                    var stableId = CollisionWorldCompiler.ResolveStableId(node.StableId, node.SourcePath);
                    var baked = buffer.Shapes.OfType<CollisionBox>().SingleOrDefault(shape => shape.StableId == stableId);
                    Assert.That(baked, Is.Not.Null, node.SourcePath);
                    Assert.That(baked.LayerMask, Is.EqualTo(CollisionLayers.CharacterMovement), node.SourcePath);
                }
            });
        }
        // Guards the terrain bake mapping: the baked surface must match the Unity Terrain at
        // every heightmap sample away from the tunnel portals.
        [Test]
        public void BakedHighlandsCollisionMatchesTheTerrainAtItsSamples()
        {
            var scene = SceneManager.GetSceneByPath(DevelopmentWorld2ScenePath);
            var openedForTest = !scene.IsValid() || !scene.isLoaded;
            if (openedForTest)
            {
                scene = EditorSceneManager.OpenScene(
                    DevelopmentWorld2ScenePath,
                    OpenSceneMode.Additive);
            }

            try
            {
                var terrain = FindGameObject(scene, "HighlandsTerrain").GetComponent<Terrain>();
                Assert.That(UnityWorldCollisionLoader.TryLoad(
                    "development-world-2",
                    out var collisionWorld,
                    out var error), Is.True, error);
                var buffer = new CollisionQueryBuffer();
                var origin = terrain.transform.position;
                for (var z = 0; z <= 128; z += 7)
                {
                    for (var x = 0; x <= 128; x += 5)
                    {
                        if (x >= 45 && x <= 55)
                        {
                            continue;
                        }

                        var point = new Vector3(origin.x + x, 0f, origin.z + z);
                        var expected = origin.y + terrain.SampleHeight(point);
                        Assert.That(CollisionRaycast.TryRaycast(
                            collisionWorld,
                            new SimulationVector3(point.x, 100f, point.z),
                            new SimulationVector3(0f, -1f, 0f),
                            200f,
                            CollisionLayers.CharacterMovement,
                            buffer,
                            out var hit), Is.True, point.ToString());
                        Assert.That(hit.Point.Y, Is.EqualTo(expected).Within(0.001f), point.ToString());
                    }
                }
            }
            finally
            {
                if (openedForTest)
                {
                    EditorSceneManager.CloseScene(scene, true);
                }
            }
        }

        // The baked collision of the mine matches its terrain tiles at heightmap samples on every
        // tile edge and inside the tiles, so the tiles meet without a seam in the collision too.
        [Test]
        public void BakedMineCollisionMatchesItsTerrainAcrossTheTileEdges()
        {
            Assert.That(UnityWorldCollisionLoader.TryLoad("development-world-2", out var collisionWorld, out var error), Is.True, error);
            WithScene(DevelopmentWorld2ScenePath, scene =>
            {
                var mine = FindGameObject(scene, DevelopmentWorld2Builder.MineGroupName);
                var terrains = mine.GetComponentsInChildren<TerrainCollider>(true);
                Assert.That(terrains, Has.Length.EqualTo(DevelopmentWorld2Builder.MineTiles * DevelopmentWorld2Builder.MineTiles));
                var buffer = new CollisionQueryBuffer();
                var place = DevelopmentWorldBuilder.LoadManifest(DevelopmentWorld2Builder.WorldId).places
                    .Single(candidate => candidate.id == DevelopmentWorld2Builder.MinePlaceId).bounds;
                // Lines along Z and along X every half tile, through the tile edges, with a
                // heightmap sample every 3.5 m along each line.
                var half = DevelopmentWorld2Builder.MineTileSize * 0.5f;
                var points = new List<Vector3>();
                for (var line = place.minimumX + half; line < place.maximumX; line += half)
                {
                    for (var along = place.minimumZ + 1f; along < place.maximumZ; along += 3.5f)
                    {
                        points.Add(new Vector3(line, 0f, along));
                        points.Add(new Vector3(place.minimumX + (along - place.minimumZ), 0f, place.minimumZ + (line - place.minimumX)));
                    }
                }

                var checkedPoints = 0;
                foreach (var point in points)
                {
                    // A sample beside a hole, the top of the rock, has no collision there.
                    foreach (var terrain in terrains.Where(terrain => Covers(terrain, point) && !TouchesAHole(terrain, point)))
                    {
                        checkedPoints++;
                        var expected = TerrainSurfaceHeight(terrain, point);
                        Assert.That(CollisionRaycast.TryRaycast(
                            collisionWorld,
                            new SimulationVector3(point.x, 100f, point.z),
                            new SimulationVector3(0f, -1f, 0f),
                            200f,
                            CollisionLayers.Terrain,
                            buffer,
                            out var hit), Is.True, point.ToString());
                        Assert.That(hit.Point.Y, Is.EqualTo(expected).Within(0.001f), terrain.name + " at " + point);
                    }
                }

                Assert.That(checkedPoints, Is.GreaterThan(50), "Too few samples lie off the holes.");
            });
        }

        // Whether a cell of the terrain that touches the point is a hole.
        private static bool TouchesAHole(TerrainCollider terrain, Vector3 point)
        {
            var data = terrain.terrainData;
            var cells = data.holesResolution;
            var origin = terrain.transform.position;
            var cellX = (point.x - origin.x) / data.size.x * cells;
            var cellZ = (point.z - origin.z) / data.size.z * cells;
            for (var z = Mathf.FloorToInt(cellZ - 0.001f); z <= Mathf.FloorToInt(cellZ + 0.001f); z++)
            {
                for (var x = Mathf.FloorToInt(cellX - 0.001f); x <= Mathf.FloorToInt(cellX + 0.001f); x++)
                {
                    if (x >= 0 && z >= 0 && x < cells && z < cells && !data.GetHoles(x, z, 1, 1)[0, 0])
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        // A click from the camera behind a wall of the upper cellar reaches the floor behind it:
        // with the baked collision of Development World 2, a ray from above and outside each of
        // the four outer walls, at the default pitch of 40 degrees, toward the floor 2 m inside
        // the wall finds that floor with the scene's one-sided walls, and stops on the wall's
        // outer face without them, since the collision still holds the wall's whole box.
        [Test]
        public void AClickReachesTheUpperCellarsFloorBehindEachOfItsWalls()
        {
            Assert.That(UnityWorldCollisionLoader.TryLoad("development-world-2", out var collisionWorld, out var error), Is.True, error);
            var place = DevelopmentWorldBuilder.LoadManifest(DevelopmentWorld2Builder.WorldId).places
                .Single(candidate => candidate.id == DevelopmentWorld2Builder.CellarPlaceId).bounds;
            const float pitch = 40f;
            const float inside = 2f;
            var wall = DevelopmentWorld2Builder.CellarWallThickness;
            WithScene(DevelopmentWorld2ScenePath, scene =>
            {
                var walls = new OneSidedWalls(scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<OneSidedWall>(true))
                    .ToArray());
                Assert.That(walls.Count, Is.GreaterThan(0));
                var buffer = new CollisionQueryBuffer();

                // Per wall: the camera's yaw, which looks across the wall into the room, the floor
                // point 2 m inside the wall's inner face, away from the stair, the furniture, and
                // the stairwell, and the outer face's coordinate along the view.
                var views = new[]
                {
                    ("north", 180f, new Vector3(15f, 0f, place.maximumZ - wall - inside), place.maximumZ),
                    ("south", 0f, new Vector3(15f, 0f, place.minimumZ + wall + inside), place.minimumZ),
                    ("west", 90f, new Vector3(place.minimumX + wall + inside, 0f, 1006f), place.minimumX),
                    ("east", 270f, new Vector3(place.maximumX - wall - inside, 0f, 1010f), place.maximumX)
                };
                foreach (var (side, yaw, floor, outerFace) in views)
                {
                    var direction = Quaternion.Euler(pitch, yaw, 0f) * Vector3.forward;
                    var ray = new Ray(floor - (direction * 20f), direction);
                    Assert.That(
                        CutawayGroundRay.TryCast(collisionWorld, null, walls, ray, 100f, CollisionLayers.CharacterMovement, buffer, out var point),
                        Is.True,
                        side);
                    Assert.That(Vector3.Distance(point, floor), Is.LessThan(0.01f), side + " wall: the floor behind it, not " + point);

                    Assert.That(
                        CutawayGroundRay.TryCast(collisionWorld, null, null, ray, 100f, CollisionLayers.CharacterMovement, buffer, out point),
                        Is.True,
                        side);
                    var across = side == "north" || side == "south" ? point.z : point.x;
                    Assert.That(across, Is.EqualTo(outerFace).Within(0.01f), side + " wall without one-sided walls: its outer face, not " + point);
                    Assert.That(point.y, Is.InRange(0.1f, DevelopmentWorld2Builder.CellarWallHeight), side);
                }
            });
        }

        // The top of the mine's rock is open: on every terrain tile exactly the cells whose four
        // corners are the rock's top are holes, so no floor cell is one, and the baked collision
        // has nothing over those cells near the rock's top, so nothing stands at or above the
        // walls' top.
        [Test]
        public void TheMinesRockTopIsOpen()
        {
            Assert.That(UnityWorldCollisionLoader.TryLoad("development-world-2", out var collisionWorld, out var error), Is.True, error);
            var place = DevelopmentWorldBuilder.LoadManifest(DevelopmentWorld2Builder.WorldId).places
                .Single(candidate => candidate.id == DevelopmentWorld2Builder.MinePlaceId).bounds;
            var top = DevelopmentWorld2Builder.MineRockTopCells(place);
            var cellsPerTile = DevelopmentWorld2Builder.MineHeightmapResolution - 1;
            Assert.That(top.GetLength(0), Is.EqualTo(cellsPerTile * DevelopmentWorld2Builder.MineTiles));
            WithScene(DevelopmentWorld2ScenePath, scene =>
            {
                var topCells = 0;
                var buffer = new CollisionQueryBuffer();
                var cell = DevelopmentWorld2Builder.MineTileSize / cellsPerTile;
                for (var tileZ = 0; tileZ < DevelopmentWorld2Builder.MineTiles; tileZ++)
                {
                    for (var tileX = 0; tileX < DevelopmentWorld2Builder.MineTiles; tileX++)
                    {
                        var name = DevelopmentWorld2Builder.MinePrefix + "Terrain_" + tileX + "_" + tileZ;
                        var terrain = FindGameObject(scene, name).GetComponent<TerrainCollider>();
                        var data = terrain.terrainData;
                        var terrainY = terrain.transform.position.y;
                        Assert.That(data.holesResolution, Is.EqualTo(cellsPerTile), name);
                        var solid = data.GetHoles(0, 0, cellsPerTile, cellsPerTile);
                        for (var z = 0; z < cellsPerTile; z++)
                        {
                            for (var x = 0; x < cellsPerTile; x++)
                            {
                                var column = (tileX * cellsPerTile) + x;
                                var row = (tileZ * cellsPerTile) + z;
                                var center = new Vector3(place.minimumX + ((column + 0.5f) * cell), 0f, place.minimumZ + ((row + 0.5f) * cell));
                                Assert.That(solid[z, x], Is.EqualTo(!top[column, row]), name + " at " + center);
                                if (!top[column, row])
                                {
                                    continue;
                                }

                                // The rock's top at the cell is the lowest of its corners' heights,
                                // which the hole keeps; only something lower, such as the end of a
                                // chasm's curb, may stand in it.
                                topCells++;
                                var rockTop = terrainY + Mathf.Min(
                                    Mathf.Min(data.GetHeight(x, z), data.GetHeight(x + 1, z)),
                                    Mathf.Min(data.GetHeight(x, z + 1), data.GetHeight(x + 1, z + 1)));
                                var found = CollisionRaycast.TryRaycast(
                                    collisionWorld,
                                    new SimulationVector3(center.x, 100f, center.z),
                                    new SimulationVector3(0f, -1f, 0f),
                                    200f,
                                    CollisionLayers.All,
                                    buffer,
                                    out var hit);
                                Assert.That(
                                    !found || hit.Point.Y < rockTop - DevelopmentWorldBuilder.StepHeight,
                                    Is.True,
                                    "The baked collision holds a shape at the rock's top " + rockTop + " at " + center + ": " + hit.Point.Y);
                            }
                        }
                    }
                }

                // The outer 3 m of the place are always top, and more of the rock is.
                var cells = top.GetLength(0);
                var inner = cells - (2 * Mathf.RoundToInt(DevelopmentWorld2Builder.MineClosedRim / cell));
                Assert.That(topCells, Is.GreaterThan((cells * cells) - (inner * inner)));
            });
        }

        // The mine's model stands on its terrain. The terrain's rising side never lies in front
        // of the rock's face: each point of a Rock piece over a cell of the rock's rising side, of
        // a LedgeFace piece over a cell steep across Z only, the ledge's edge, and of a RampSide
        // piece over a cell steep across X only, the ramp's side, lies at most 0.03 m below the
        // terrain. Over a floor cell a face's foot reaches below the floor by design and over the
        // chasm into the dark; at a corner where two faces meet, one ends behind the other, which
        // covers it, so those points are left out. Every post, pillar, and torch stand stands on
        // the terrain, and the bridge's deck spans the chasm from floor to floor.
        [Test]
        public void TheMinesModelStandsOnItsTerrain()
        {
            var place = DevelopmentWorldBuilder.LoadManifest(DevelopmentWorld2Builder.WorldId).places
                .Single(candidate => candidate.id == DevelopmentWorld2Builder.MinePlaceId).bounds;
            var cells = DevelopmentWorld2Builder.MineCells(place);
            var cell = DevelopmentWorld2Builder.MineTileSize / (DevelopmentWorld2Builder.MineHeightmapResolution - 1);
            WithScene(DevelopmentWorld2ScenePath, scene =>
            {
                var terrains = FindGameObject(scene, DevelopmentWorld2Builder.MineGroupName).GetComponentsInChildren<TerrainCollider>(true);
                float TerrainHeight(Vector3 point) => MineTerrainHeight(terrains, point);

                // Points over each triangle: its middle, six inner points, and its corners.
                var weights = new[]
                {
                    new Vector3(1f / 3f, 1f / 3f, 1f / 3f), new Vector3(0.8f, 0.1f, 0.1f), new Vector3(0.1f, 0.8f, 0.1f),
                    new Vector3(0.1f, 0.1f, 0.8f), new Vector3(0.45f, 0.45f, 0.1f), new Vector3(0.45f, 0.1f, 0.45f),
                    new Vector3(0.1f, 0.45f, 0.45f), new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f), new Vector3(0f, 0f, 1f)
                };
                var model = MineModel(scene);
                var faces = new[]
                {
                    ("Rock", DevelopmentWorld2Builder.MineCellKind.Rock, 1000),
                    ("LedgeFace", DevelopmentWorld2Builder.MineCellKind.SteepAcrossZ, 100),
                    ("RampSide", DevelopmentWorld2Builder.MineCellKind.SteepAcrossX, 25)
                };
                foreach (var (face, kind, fewest) in faces)
                {
                    var checkedPoints = 0;
                    var buried = new List<string>();
                    foreach (var filter in model.GetComponentsInChildren<MeshFilter>(true)
                                 .Where(candidate => candidate.name.StartsWith(face, System.StringComparison.Ordinal)))
                    {
                        var matrix = filter.transform.localToWorldMatrix;
                        var vertices = filter.sharedMesh.vertices;
                        var triangles = filter.sharedMesh.triangles;
                        for (var corner = 0; corner < triangles.Length; corner += 3)
                        {
                            var a = matrix.MultiplyPoint3x4(vertices[triangles[corner]]);
                            var b = matrix.MultiplyPoint3x4(vertices[triangles[corner + 1]]);
                            var c = matrix.MultiplyPoint3x4(vertices[triangles[corner + 2]]);
                            foreach (var weight in weights)
                            {
                                var point = (a * weight.x) + (b * weight.y) + (c * weight.z);
                                var column = Mathf.FloorToInt((point.x - place.minimumX) / cell);
                                var row = Mathf.FloorToInt((point.z - place.minimumZ) / cell);
                                if (cells[column, row] != kind)
                                {
                                    continue;
                                }

                                checkedPoints++;
                                var below = TerrainHeight(point) - point.y;
                                if (below > 0.03f)
                                {
                                    buried.Add(filter.name + " at " + point.ToString("F3") + " lies " + below.ToString("F3") + " m below the terrain");
                                }
                            }
                        }
                    }

                    Assert.That(buried, Is.Empty, face);
                    Assert.That(checkedPoints, Is.GreaterThan(fewest), face + ": too few points over its cells.");
                }

                // The foot of every post, pillar, and torch stand lies on the terrain at its middle.
                var feet = model.GetComponentsInChildren<BoxCollider>(true)
                    .Where(box => box.name.StartsWith("Col_Box_Pillar", System.StringComparison.Ordinal)
                        || box.name.StartsWith("Col_Box_Torch", System.StringComparison.Ordinal)
                        || box.name.Contains("Post"))
                    .ToArray();
                Assert.That(feet, Has.Length.EqualTo(37));
                foreach (var box in feet)
                {
                    var bounds = box.bounds;
                    Assert.That(bounds.min.y, Is.EqualTo(TerrainHeight(bounds.center)).Within(0.02f), box.name);
                }

                // The deck lies on the floor beyond both rims at the deck's top, over the chasm.
                var deck = MinePiece(scene, "Col_Box_BridgeDeck").GetComponent<BoxCollider>().bounds;
                Assert.That(deck.max.y, Is.EqualTo(DevelopmentWorld2Builder.MineBridgeDeckTop).Within(0.001f));
                Assert.That(deck.min.x, Is.LessThan(DevelopmentWorld2Builder.MineChasmWestX));
                Assert.That(deck.max.x, Is.GreaterThan(DevelopmentWorld2Builder.MineChasmEastX));
                foreach (var end in new[] { deck.min.x + 0.05f, deck.max.x - 0.05f })
                {
                    var floor = TerrainHeight(new Vector3(end, 0f, deck.center.z));
                    Assert.That(floor, Is.EqualTo(DevelopmentWorld2Builder.MineUpperFloor).Within(0.01f), "deck end at " + end);
                    Assert.That(floor, Is.LessThanOrEqualTo(deck.max.y));
                }

                Assert.That(
                    TerrainHeight(deck.center),
                    Is.LessThan(DevelopmentWorld2Builder.MineUpperFloor - DevelopmentWorld2Builder.MineChasmDepth + 1f));
            });
        }

        // The mine's foot lines are the foot of its model's rock face. They are one closed line
        // with the open area on its left. Every vertex of a Rock piece at least 0.15 m below the
        // terrain, the lowest point of a crease of the face, lies within 0.14 m of the line and
        // not outside it, and every corner of the line has such a point near it.
        [Test]
        public void TheMinesRockFaceStandsOnItsFootLine()
        {
            var place = DevelopmentWorldBuilder.LoadManifest(DevelopmentWorld2Builder.WorldId).places
                .Single(candidate => candidate.id == DevelopmentWorld2Builder.MinePlaceId).bounds;
            var lines = DevelopmentWorld2Builder.MineFootLines(place);
            Assert.That(lines, Has.Count.EqualTo(1));
            var area = 0f;
            for (var index = 0; index < lines[0].Length; index++)
            {
                var a = lines[0][index];
                var b = lines[0][(index + 1) % lines[0].Length];
                area += ((a.x * b.y) - (b.x * a.y)) * 0.5f;
            }

            Assert.That(area, Is.GreaterThan(0f), "The open area lies on the foot line's left.");
            WithScene(DevelopmentWorld2ScenePath, scene =>
            {
                var terrains = FindGameObject(scene, DevelopmentWorld2Builder.MineGroupName).GetComponentsInChildren<TerrainCollider>(true);
                var feet = new List<Vector2>();
                var wrong = new List<string>();
                foreach (var filter in MineModel(scene).GetComponentsInChildren<MeshFilter>(true)
                             .Where(candidate => candidate.name.StartsWith("Rock", System.StringComparison.Ordinal)))
                {
                    var matrix = filter.transform.localToWorldMatrix;
                    foreach (var vertex in filter.sharedMesh.vertices)
                    {
                        var point = matrix.MultiplyPoint3x4(vertex);
                        if (MineTerrainHeight(terrains, point) - point.y < 0.15f)
                        {
                            continue;
                        }

                        var foot = new Vector2(point.x, point.z);
                        feet.Add(foot);
                        var inside = InsideFootLines(lines, foot, out var distance);
                        if (distance > 0.14f || (!inside && distance > 0.001f))
                        {
                            wrong.Add(filter.name + " at " + point.ToString("F3") + " lies " + distance.ToString("F3")
                                + " m " + (inside ? "inside" : "outside") + " the foot line");
                        }
                    }
                }

                Assert.That(wrong, Is.Empty);
                Assert.That(feet, Has.Count.GreaterThanOrEqualTo(300));
                var bare = lines.SelectMany(line => line)
                    .Where(corner => !feet.Any(foot => Vector2.Distance(foot, corner) <= 0.2f))
                    .Select(corner => corner.ToString("F3"))
                    .ToArray();
                Assert.That(bare, Is.Empty, "Corners of the foot line without a crease's foot near them.");
            });
        }

        // The mine's floor meshes draw exactly its floor, on the surface a character stands on.
        // Each tile that holds floor has one mesh, MineFloor_<x>_<z> below the mine's group at
        // the tile's origin, drawn with the lit floor material, receiving shadows, casting none,
        // and without a collider. A point in a floor cell, all four samples in the open area,
        // none in the chasm, and not steep, that lies inside the rock's foot line by more than a
        // millimeter lies in a triangle of its tile's mesh; a point in any other cell, or outside
        // the foot line by more than a millimeter, lies in none. The middle of every cell is
        // tested, and a 4 by 4 grid in every floor cell beside another cell. Every corner and
        // every triangle's middle lies within 2 mm of the collision's surface below it, read on
        // the bake's triangles; every triangle faces up, no normal leans more than the steepest
        // floor, so the rock beside the floor does not tilt the light on its edge, and two tiles
        // agree on the normal of a sample they share. A floor cell is no hole and no steeper than the
        // rule, read from the terrain's own heights, and the middle of the hall, of the passage to
        // it, and of the ledge is drawn.
        [Test]
        public void TheMinesFloorMeshesDrawExactlyItsFloor()
        {
            var place = DevelopmentWorldBuilder.LoadManifest(DevelopmentWorld2Builder.WorldId).places
                .Single(candidate => candidate.id == DevelopmentWorld2Builder.MinePlaceId).bounds;
            var cells = DevelopmentWorld2Builder.MineCells(place);
            var lines = DevelopmentWorld2Builder.MineFootLines(place);
            const int tiles = DevelopmentWorld2Builder.MineTiles;
            var cellsPerTile = DevelopmentWorld2Builder.MineHeightmapResolution - 1;
            var cell = DevelopmentWorld2Builder.MineTileSize / cellsPerTile;
            var steep = cell * Mathf.Tan(40f * Mathf.Deg2Rad);
            var count = cells.GetLength(0);
            Assert.That(count, Is.EqualTo(cellsPerTile * tiles));
            bool IsFloor(int x, int z) => x >= 0 && z >= 0 && x < count && z < count
                && cells[x, z] == DevelopmentWorld2Builder.MineCellKind.Floor;

            WithScene(DevelopmentWorld2ScenePath, scene =>
            {
                var wrong = new List<string>();

                // The world triangles of every mesh, listed in each cell they reach, and the
                // normal each tile gives a sample.
                var inCell = new Dictionary<(int X, int Z), List<(int Tile, Vector3 A, Vector3 B, Vector3 C)>>();
                var sampleNormals = new Dictionary<(int X, int Z), Vector3>();
                (int X, int Z) CellOf(Vector3 point) => (
                    Mathf.FloorToInt((point.x - place.minimumX) / cell),
                    Mathf.FloorToInt((point.z - place.minimumZ) / cell));
                for (var tileZ = 0; tileZ < tiles; tileZ++)
                {
                    for (var tileX = 0; tileX < tiles; tileX++)
                    {
                        var name = DevelopmentWorld2Builder.MinePrefix + "Floor_" + tileX + "_" + tileZ;
                        var floor = FindGameObject(scene, name);
                        var holdsFloor = false;
                        for (var z = 0; z < cellsPerTile && !holdsFloor; z++)
                        {
                            for (var x = 0; x < cellsPerTile && !holdsFloor; x++)
                            {
                                holdsFloor = IsFloor((tileX * cellsPerTile) + x, (tileZ * cellsPerTile) + z);
                            }
                        }

                        if (!holdsFloor)
                        {
                            Assert.That(floor, Is.Null, name);
                            continue;
                        }

                        Assert.That(floor, Is.Not.Null, name);
                        var collision = FindGameObject(scene, DevelopmentWorld2Builder.MinePrefix + "Terrain_" + tileX + "_" + tileZ)
                            .GetComponent<TerrainCollider>();
                        Assert.That(floor.transform.parent.name, Is.EqualTo(DevelopmentWorld2Builder.MineGroupName), name);
                        Assert.That(floor.transform.position, Is.EqualTo(collision.transform.position), name);
                        Assert.That(floor.transform.rotation, Is.EqualTo(Quaternion.identity), name);
                        Assert.That(floor.transform.lossyScale, Is.EqualTo(Vector3.one), name);
                        Assert.That(floor.isStatic, Is.True, name);
                        Assert.That(floor.GetComponent<Collider>(), Is.Null, name);
                        var renderer = floor.GetComponent<MeshRenderer>();
                        Assert.That(AssetDatabase.GetAssetPath(renderer.sharedMaterial), Is.EqualTo(DevelopmentWorldPalette.MineFloorMaterialPath), name);
                        Assert.That(renderer.sharedMaterial.shader.name, Is.Not.EqualTo(DevelopmentWorldPalette.UnlitShaderName), name);
                        Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.Off), name);
                        Assert.That(renderer.receiveShadows, Is.True, name);
                        var mesh = floor.GetComponent<MeshFilter>().sharedMesh;
                        Assert.That(
                            AssetDatabase.GetAssetPath(mesh),
                            Is.EqualTo("Assets/Art/Terrain/DevelopmentWorld2/M_DevelopmentWorld2_MineFloor_" + tileX + "_" + tileZ + ".asset"),
                            name);

                        var tile = (tileZ * tiles) + tileX;
                        var matrix = floor.transform.localToWorldMatrix;
                        var vertices = mesh.vertices.Select(vertex => matrix.MultiplyPoint3x4(vertex)).ToArray();
                        var normals = mesh.normals;
                        for (var index = 0; index < vertices.Length; index++)
                        {
                            var vertex = vertices[index];
                            var below = vertex.y - TerrainSurfaceHeight(collision, vertex);
                            if (Mathf.Abs(below) > 0.002f)
                            {
                                wrong.Add(name + " corner " + vertex.ToString("F3") + " lies " + below.ToString("F4") + " m off the collision");
                            }

                            if (normals[index].y < Mathf.Cos(40f * Mathf.Deg2Rad))
                            {
                                wrong.Add(name + " corner " + vertex.ToString("F3") + " has the normal " + normals[index].ToString("F3"));
                            }

                            var sampleX = (vertex.x - place.minimumX) / cell;
                            var sampleZ = (vertex.z - place.minimumZ) / cell;
                            if (Mathf.Abs(sampleX - Mathf.Round(sampleX)) > 1e-4f || Mathf.Abs(sampleZ - Mathf.Round(sampleZ)) > 1e-4f)
                            {
                                continue;
                            }

                            var sample = (Mathf.RoundToInt(sampleX), Mathf.RoundToInt(sampleZ));
                            if (!sampleNormals.TryGetValue(sample, out var shared))
                            {
                                sampleNormals[sample] = normals[index];
                            }
                            else if (Vector3.Distance(shared, normals[index]) > 1e-5f)
                            {
                                wrong.Add(name + " sample " + vertex.ToString("F3") + " has the normal " + normals[index].ToString("F5")
                                    + " where a neighbor has " + shared.ToString("F5"));
                            }
                        }

                        var triangles = mesh.triangles;
                        for (var corner = 0; corner < triangles.Length; corner += 3)
                        {
                            var a = vertices[triangles[corner]];
                            var b = vertices[triangles[corner + 1]];
                            var c = vertices[triangles[corner + 2]];
                            if (Vector3.Cross(b - a, c - a).y <= 0f)
                            {
                                wrong.Add(name + " triangle at " + a.ToString("F3") + " does not face up");
                            }

                            var middle = (a + b + c) / 3f;
                            var off = middle.y - TerrainSurfaceHeight(collision, middle);
                            if (Mathf.Abs(off) > 0.002f)
                            {
                                wrong.Add(name + " triangle middle " + middle.ToString("F3") + " lies " + off.ToString("F4") + " m off the collision");
                            }

                            var low = CellOf(Vector3.Min(Vector3.Min(a, b), c) + new Vector3(1e-4f, 0f, 1e-4f));
                            var high = CellOf(Vector3.Max(Vector3.Max(a, b), c) - new Vector3(1e-4f, 0f, 1e-4f));
                            for (var z = low.Z; z <= high.Z; z++)
                            {
                                for (var x = low.X; x <= high.X; x++)
                                {
                                    if (!inCell.TryGetValue((x, z), out var listed))
                                    {
                                        inCell[(x, z)] = listed = new List<(int Tile, Vector3 A, Vector3 B, Vector3 C)>();
                                    }

                                    listed.Add((tile, a, b, c));
                                }
                            }
                        }
                    }
                }

                // The tile of the first triangle that holds the point seen from above, or -1.
                int DrawnBy(Vector2 point)
                {
                    var key = CellOf(new Vector3(point.x, 0f, point.y));
                    if (!inCell.TryGetValue(key, out var listed))
                    {
                        return -1;
                    }

                    foreach (var (tile, a, b, c) in listed)
                    {
                        float Side(Vector3 from, Vector3 to) => ((to.x - from.x) * (point.y - from.z)) - ((to.z - from.z) * (point.x - from.x));
                        var ab = Side(a, b);
                        var bc = Side(b, c);
                        var ca = Side(c, a);
                        if ((ab <= 1e-7f && bc <= 1e-7f && ca <= 1e-7f) || (ab >= -1e-7f && bc >= -1e-7f && ca >= -1e-7f))
                        {
                            return tile;
                        }
                    }

                    return -1;
                }

                var probes = 0;
                for (var z = 0; z < count; z++)
                {
                    for (var x = 0; x < count; x++)
                    {
                        var isFloor = IsFloor(x, z);
                        var beside = false;
                        for (var neighbor = 0; isFloor && neighbor < 9; neighbor++)
                        {
                            beside |= !IsFloor(x + (neighbor % 3) - 1, z + (neighbor / 3) - 1);
                        }

                        var steps = beside ? 4 : 1;
                        var expectedTile = ((z / cellsPerTile) * tiles) + (x / cellsPerTile);
                        for (var stepZ = 0; stepZ < steps; stepZ++)
                        {
                            for (var stepX = 0; stepX < steps; stepX++)
                            {
                                var point = new Vector2(
                                    place.minimumX + ((x + ((stepX + 0.5f) / steps)) * cell),
                                    place.minimumZ + ((z + ((stepZ + 0.5f) / steps)) * cell));
                                var drawn = isFloor;
                                if (isFloor)
                                {
                                    drawn = InsideFootLines(lines, point, out var distance);
                                    if (distance <= 0.001f)
                                    {
                                        continue;
                                    }
                                }

                                probes++;
                                var tile = DrawnBy(point);
                                if ((tile >= 0) != drawn || (drawn && tile != expectedTile))
                                {
                                    wrong.Add("The point " + point.ToString("F4") + " in a " + cells[x, z] + " cell "
                                        + (drawn ? "is not drawn by its tile's mesh, but by " + tile : "is drawn by tile " + tile));
                                }
                            }
                        }

                        // The terrain's own heights: a floor cell is no hole and not steep.
                        if (!isFloor)
                        {
                            continue;
                        }

                        var data = FindGameObject(scene, DevelopmentWorld2Builder.MinePrefix + "Terrain_" + (x / cellsPerTile) + "_" + (z / cellsPerTile))
                            .GetComponent<TerrainCollider>().terrainData;
                        var cellX = x % cellsPerTile;
                        var cellZ = z % cellsPerTile;
                        var heights = new[]
                        {
                            data.GetHeight(cellX, cellZ), data.GetHeight(cellX + 1, cellZ),
                            data.GetHeight(cellX, cellZ + 1), data.GetHeight(cellX + 1, cellZ + 1)
                        };
                        if (!data.GetHoles(cellX, cellZ, 1, 1)[0, 0] || heights.Max() - heights.Min() > steep)
                        {
                            wrong.Add("The floor cell " + x + "," + z + " is a hole or steep");
                        }
                    }
                }

                Assert.That(wrong.Take(20), Is.Empty, wrong.Count + " breaks of the floor rule");
                Assert.That(probes, Is.GreaterThan(count * count), "Too few points were tested.");
                foreach (var point in new[] { new Vector2(344f, 1042.5f), new Vector2(326f, 1055f), new Vector2(348f, 1054f) })
                {
                    Assert.That(DrawnBy(point), Is.GreaterThanOrEqualTo(0), point.ToString());
                }
            });
        }

        private static bool Covers(TerrainCollider terrain, Vector3 point)
        {
            var origin = terrain.transform.position;
            var size = terrain.terrainData.size;
            return point.x >= origin.x && point.x <= origin.x + size.x && point.z >= origin.z && point.z <= origin.z + size.z;
        }

        // The height of the mine's collision terrain at a point's X and Z.
        private static float MineTerrainHeight(TerrainCollider[] terrains, Vector3 point)
        {
            return TerrainSurfaceHeight(terrains.First(candidate => Covers(candidate, point)), point);
        }

        // The height of a terrain's collision at a point's X and Z, on the two triangles that
        // the bake splits each cell into along the diagonal from its lowest to its highest sample
        // coordinates, as CollisionHeightfieldAuthoringEntry does.
        private static float TerrainSurfaceHeight(TerrainCollider terrain, Vector3 point)
        {
            var data = terrain.terrainData;
            var origin = terrain.transform.position;
            var cells = data.heightmapResolution - 1;
            var x = (point.x - origin.x) / data.size.x * cells;
            var z = (point.z - origin.z) / data.size.z * cells;
            var cellX = Mathf.Clamp(Mathf.FloorToInt(x), 0, cells - 1);
            var cellZ = Mathf.Clamp(Mathf.FloorToInt(z), 0, cells - 1);
            var alongX = x - cellX;
            var alongZ = z - cellZ;
            var lowLow = data.GetHeight(cellX, cellZ);
            var highLow = data.GetHeight(cellX + 1, cellZ);
            var lowHigh = data.GetHeight(cellX, cellZ + 1);
            var highHigh = data.GetHeight(cellX + 1, cellZ + 1);
            var height = alongZ >= alongX
                ? lowLow + ((lowHigh - lowLow) * alongZ) + ((highHigh - lowHigh) * alongX)
                : lowLow + ((highLow - lowLow) * alongX) + ((highHigh - highLow) * alongZ);
            return origin.y + height;
        }

        // Whether a point lies inside the closed lines by the even-odd rule, and its distance from
        // the nearest of their sides.
        private static bool InsideFootLines(List<Vector2[]> lines, Vector2 point, out float distance)
        {
            var inside = false;
            distance = float.MaxValue;
            foreach (var line in lines)
            {
                for (var index = 0; index < line.Length; index++)
                {
                    var a = line[index];
                    var b = line[(index + 1) % line.Length];
                    if ((a.y > point.y) != (b.y > point.y) && point.x < a.x + ((point.y - a.y) / (b.y - a.y) * (b.x - a.x)))
                    {
                        inside = !inside;
                    }

                    var along = b - a;
                    var t = Mathf.Clamp01(Vector2.Dot(point - a, along) / along.sqrMagnitude);
                    distance = Mathf.Min(distance, Vector2.Distance(point, a + (along * t)));
                }
            }

            return inside;
        }

        private static void WithScene(string scenePath, System.Action<Scene> assertions)
        {
            var scene = SceneManager.GetSceneByPath(scenePath);
            var openedForTest = !scene.IsValid() || !scene.isLoaded;
            if (openedForTest)
            {
                scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            }

            try
            {
                assertions(scene);
            }
            finally
            {
                if (openedForTest)
                {
                    EditorSceneManager.CloseScene(scene, true);
                }
            }
        }

        // The number of chunks a rectangle covers: a rectangle that ends on a chunk edge stays out
        // of the next chunk, as the bake places shapes.
        private static int ChunksOf(float minimumX, float maximumX, float minimumZ, float maximumZ, float chunkSize)
        {
            var chunksX = Mathf.FloorToInt((maximumX - 0.001f) / chunkSize) - Mathf.FloorToInt(minimumX / chunkSize) + 1;
            var chunksZ = Mathf.FloorToInt((maximumZ - 0.001f) / chunkSize) - Mathf.FloorToInt(minimumZ / chunkSize) + 1;
            return chunksX * chunksZ;
        }

        // The number of chunks that the collision of an underground place reaches: those of the
        // box colliders inside its rectangle and of the cells of its terrains that are no holes,
        // each placed as the bake places shapes.
        private static int UndergroundChunks(GameObject environment, WorldBoundsDocument place, float chunkSize)
        {
            var chunks = new HashSet<(int X, int Z)>();
            void Add(float minimumX, float maximumX, float minimumZ, float maximumZ)
            {
                for (var z = Mathf.FloorToInt(minimumZ / chunkSize); z <= Mathf.FloorToInt((maximumZ - 0.001f) / chunkSize); z++)
                {
                    for (var x = Mathf.FloorToInt(minimumX / chunkSize); x <= Mathf.FloorToInt((maximumX - 0.001f) / chunkSize); x++)
                    {
                        chunks.Add((x, z));
                    }
                }
            }

            bool Inside(Vector3 point) => point.x >= place.minimumX && point.x <= place.maximumX
                && point.z >= place.minimumZ && point.z <= place.maximumZ;

            foreach (var box in environment.GetComponentsInChildren<BoxCollider>(true).Where(box => Inside(box.bounds.center)))
            {
                Add(box.bounds.min.x, box.bounds.max.x, box.bounds.min.z, box.bounds.max.z);
            }

            foreach (var terrain in environment.GetComponentsInChildren<TerrainCollider>(true).Where(terrain => Inside(terrain.transform.position)))
            {
                var data = terrain.terrainData;
                var cells = data.holesResolution;
                var solid = data.GetHoles(0, 0, cells, cells);
                var origin = terrain.transform.position;
                var cellX = data.size.x / cells;
                var cellZ = data.size.z / cells;
                for (var z = 0; z < cells; z++)
                {
                    for (var x = 0; x < cells; x++)
                    {
                        if (solid[z, x])
                        {
                            Add(origin.x + (x * cellX), origin.x + ((x + 1) * cellX), origin.z + (z * cellZ), origin.z + ((z + 1) * cellZ));
                        }
                    }
                }
            }

            return chunks.Count;
        }

        private static void AssertInnerFace(
            Scene scene,
            string wallName,
            System.Func<Bounds, float> innerFace,
            float expected)
        {
            var wall = FindGameObject(scene, wallName);
            Assert.That(wall, Is.Not.Null, wallName + " is missing.");
            Assert.That(innerFace(wall.GetComponent<BoxCollider>().bounds), Is.EqualTo(expected).Within(0.001f), wallName);
        }
        private static GameObject FindGameObject(Scene scene, string objectName)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                var match = FindInHierarchy(root.transform, objectName);
                if (match != null)
                {
                    return match.gameObject;
                }
            }

            return null;
        }

        private static Transform FindInHierarchy(Transform current, string objectName)
        {
            if (current.name == objectName)
            {
                return current;
            }

            for (var childIndex = 0; childIndex < current.childCount; childIndex++)
            {
                var match = FindInHierarchy(current.GetChild(childIndex), objectName);
                if (match != null)
                {
                    return match;
                }
            }

            return null;
        }
    }
}
