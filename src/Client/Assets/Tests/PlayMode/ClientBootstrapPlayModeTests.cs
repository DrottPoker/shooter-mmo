using System.Collections;
using System.Linq;
using Mmorpg.Client.App;
using Mmorpg.Client.Combat;
using Mmorpg.Client.Core;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Items;
using Mmorpg.Client.Networking;
using Mmorpg.Client.Ui;
using Mmorpg.Client.WorldActors;
using Mmorpg.Client.Worlds;
using Mmorpg.WorldData.Text;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Mmorpg.Client.Tests.PlayMode
{
    public sealed class ClientBootstrapPlayModeTests
    {
        [UnityTest]
        public IEnumerator LoadingLoginSceneCreatesTheRuntimeLoginPanel()
        {
            yield return PlayModeClient.WaitForContent();
            var loadOperation = SceneManager.LoadSceneAsync(SceneNames.LoginMenu);
            Assert.That(loadOperation, Is.Not.Null);

            while (!loadOperation.isDone)
            {
                yield return null;
            }

            yield return null;

            var bootstrap = Object.FindAnyObjectByType<ClientBootstrap>();
            Assert.That(bootstrap, Is.Not.Null);

            // The item, quest, and ability catalogs and every text table, from wherever the
            // check found them.
            Assert.That(bootstrap.ContentReport.Files.Count, Is.EqualTo(3 + TextTableIds.All.Count));
            Assert.That(Object.FindAnyObjectByType<ContentCheckPanel>(), Is.Null);
            Assert.That(Object.FindAnyObjectByType<RealtimeSimulationClient>(), Is.Not.Null);
            Assert.That(Object.FindAnyObjectByType<InventoryClientController>(), Is.Not.Null);
            Assert.That(Object.FindAnyObjectByType<CorpseClientController>(), Is.Not.Null);
            Assert.That(Object.FindAnyObjectByType<WorldActorClientController>(), Is.Not.Null);
            Assert.That(Object.FindAnyObjectByType<WorldInteractionClientController>(), Is.Not.Null);
            Assert.That(Object.FindAnyObjectByType<CombatClientController>(), Is.Not.Null);
            Assert.That(Object.FindAnyObjectByType<InventoryClientController>().IsInitialized, Is.True);
            Assert.That(Object.FindAnyObjectByType<LoginMenuPanel>(), Is.Not.Null);
        }

        [UnityTest]
        public IEnumerator LoadingWorldSceneWithoutJoinedSessionDoesNotSpawnLocalPlayer()
        {
            PlayModeClient.Session.SignOut();
            Assert.That(ClientSceneLoader.IsWorldSceneAvailable(SceneNames.DevelopmentWorld1), Is.True);
            yield return PlayModeClient.WaitForContent();
            var loadOperation = ClientSceneLoader.LoadWorldScene(SceneNames.DevelopmentWorld1);
            yield return loadOperation;
            Assert.That(loadOperation.Status, Is.EqualTo(AsyncOperationStatus.Succeeded));

            yield return null;

            var context = Object.FindAnyObjectByType<WorldSceneContext>();
            Assert.That(context, Is.Not.Null);
            Assert.That(context.enabled, Is.False);
            Assert.That(Object.FindAnyObjectByType<LocalPlayerController>(), Is.Null);
            Assert.That(Object.FindAnyObjectByType<CorpsePresentationController>(), Is.Not.Null);
            Assert.That(Object.FindAnyObjectByType<WorldActorPresentationController>(), Is.Not.Null);
            Assert.That(Object.FindAnyObjectByType<WorldInteractionTargetingController>(), Is.Not.Null);
            Assert.That(Object.FindAnyObjectByType<TemporaryWorldInteractionPanel>(), Is.Not.Null);
            var worldMenu = Object.FindAnyObjectByType<WorldMenuController>();
            Assert.That(worldMenu, Is.Not.Null);
            Assert.That(worldMenu.IsMenuOpen, Is.False);
            Assert.That(worldMenu.HoverOptions, Is.Empty);
            var contextMenu = Object.FindAnyObjectByType<TemporaryWorldContextMenu>();
            Assert.That(contextMenu, Is.Not.Null);
            Assert.That(contextMenu.IsMenuVisible, Is.False);
            var messagePanel = Object.FindAnyObjectByType<TemporaryGameMessagePanel>();
            Assert.That(messagePanel, Is.Not.Null);
            Assert.That(messagePanel.VisibleTexts(), Is.Empty);

            // The chat stands below notices and beside the central bars.
            var experienceBar = Object.FindAnyObjectByType<ExperienceBar>();
            Assert.That(experienceBar, Is.Not.Null);
            Assert.That(experienceBar.IsVisible, Is.False);
            Assert.That(Object.FindAnyObjectByType<LevelUpBanner>(), Is.Not.Null);
            Assert.That(Object.FindAnyObjectByType<LevelUpEffects>(), Is.Not.Null);
            Assert.That(
                BottomOf(Object.FindAnyObjectByType<ChatHud>(), "Chat"),
                Is.EqualTo(HudLayout.ChatMargin));
            Assert.That(
                BottomOf(messagePanel, TemporaryGameMessagePanel.PanelName),
                Is.EqualTo(HudLayout.ChatMargin + HudLayout.ChatHeight + HudLayout.ColumnGap));
            Assert.That(
                BottomOf(Object.FindAnyObjectByType<TemporaryWorldInteractionPanel>(), TemporaryWorldInteractionPanel.PanelName),
                Is.EqualTo(CombatHud.ReservedBottom));
            Assert.That(CombatHud.BarBottom, Is.GreaterThanOrEqualTo(ExperienceBar.ReservedBottom));
            var combatTargeting = Object.FindAnyObjectByType<CombatTargetingController>();
            Assert.That(combatTargeting, Is.Not.Null);
            Assert.That(combatTargeting.TargetEntityId, Is.Zero);
            Assert.That(combatTargeting.AttackTargetEntityId, Is.Zero);

            // The target ring is wired and hides without a target.
            var targetRing = Object.FindAnyObjectByType<TargetRingPresentation>();
            Assert.That(targetRing, Is.Not.Null);
            Assert.That(targetRing.IsVisible, Is.False);
            Assert.That(Object.FindAnyObjectByType<CombatProjectilePresentation>(), Is.Not.Null);
            var combatHud = Object.FindAnyObjectByType<CombatHud>();
            Assert.That(combatHud, Is.Not.Null);
            Assert.That(combatHud.GetComponentInChildren<Canvas>(true), Is.Not.Null);

            // Nameplates draw below the combat HUD, so damage numbers and frames stay on top.
            var nameplates = Object.FindAnyObjectByType<WorldNameplates>();
            Assert.That(nameplates, Is.Not.Null);
            var nameplateCanvas = nameplates.GetComponentInChildren<Canvas>(true);
            Assert.That(nameplateCanvas, Is.Not.Null);
            Assert.That(nameplateCanvas.sortingOrder, Is.LessThan(combatHud.GetComponentInChildren<Canvas>(true).sortingOrder));
            var questMarkers = Object.FindAnyObjectByType<WorldQuestMarkers>();
            Assert.That(questMarkers, Is.Not.Null);
            var questMarkerCanvas = questMarkers.GetComponentInChildren<Canvas>(true);
            Assert.That(questMarkerCanvas, Is.Not.Null);
            Assert.That(questMarkerCanvas.sortingOrder, Is.LessThan(combatHud.GetComponentInChildren<Canvas>(true).sortingOrder));

            // The death overlay sorts above every panel, so an open inventory or corpse view
            // never hides a death and its countdown.
            var deathOverlayCanvas = combatHud
                .GetComponentsInChildren<Canvas>(true)
                .Single(canvas => canvas.name == CombatHud.DeathOverlayName);
            Assert.That(deathOverlayCanvas.overrideSorting, Is.True);
            var panelCanvases = new[]
            {
                Object.FindAnyObjectByType<InventoryWindows>().GetComponentInChildren<Canvas>(true),
                Object.FindAnyObjectByType<TemporaryWorldInteractionPanel>().GetComponentInChildren<Canvas>(true),
                combatHud.GetComponentInChildren<Canvas>(true),
                contextMenu.GetComponentInChildren<Canvas>(true),
                messagePanel.GetComponentInChildren<Canvas>(true),
                Object.FindAnyObjectByType<TemporaryDebugMenu>().GetComponentInChildren<Canvas>(true),
                Object.FindAnyObjectByType<TemporaryAdminMenu>().GetComponentInChildren<Canvas>(true),
            };
            Assert.That(panelCanvases, Has.None.Null);
            Assert.That(
                panelCanvases.Select(canvas => canvas.sortingOrder),
                Has.All.LessThan(deathOverlayCanvas.sortingOrder));

            // Without a joined session the HUD, the nameplates, and the quest markers show
            // nothing. Only the ten ability slots take a raycast, so a click on one never reaches
            // the World, and nothing else of the HUD blocks a world click.
            Assert.That(combatHud.IsPlayerFrameVisible, Is.False);
            Assert.That(combatHud.IsTargetFrameVisible, Is.False);
            Assert.That(combatHud.IsAbilityBarVisible, Is.False);
            Assert.That(combatHud.IsDeathOverlayVisible, Is.False);
            Assert.That(nameplates.VisibleCount, Is.Zero);
            Assert.That(questMarkers.VisibleCount, Is.Zero);
            var hudRaycastTargets = combatHud.GetComponentsInChildren<UnityEngine.UI.Graphic>(true)
                .Where(graphic => graphic.raycastTarget)
                .ToArray();
            Assert.That(hudRaycastTargets, Has.Length.EqualTo(20), "The slots of the ability bar and the action bar.");
            Assert.That(hudRaycastTargets.Select(graphic => graphic.GetComponent<HudSlotView>()), Has.None.Null);
            Assert.That(
                nameplates.GetComponentsInChildren<UnityEngine.UI.Graphic>(true)
                    .Concat(questMarkers.GetComponentsInChildren<UnityEngine.UI.Graphic>(true))
                    .Where(graphic => graphic.raycastTarget)
                    .Select(graphic => graphic.name),
                Is.Empty);
            // The inventory windows start closed and open on their own.
            var inventoryWindows = Object.FindAnyObjectByType<InventoryWindows>();
            Assert.That(inventoryWindows, Is.Not.Null);
            Assert.That(inventoryWindows.IsAnyOpen, Is.False);
            Assert.That(inventoryWindows.GetComponentInChildren<Canvas>(true), Is.Not.Null);
            inventoryWindows.SetInventoryOpen(true);
            yield return null;
            Assert.That(inventoryWindows.IsInventoryOpen, Is.True);
            Assert.That(inventoryWindows.IsEquipmentOpen, Is.False);
            Assert.That(inventoryWindows.IsStorageOpen, Is.False);
            inventoryWindows.SetEquipmentOpen(true);
            yield return null;
            Assert.That(inventoryWindows.IsEquipmentOpen, Is.True);
            inventoryWindows.CloseAll();
            Assert.That(inventoryWindows.IsAnyOpen, Is.False);
        }

        // Both menus start closed. The Debug menu draws no collision until its toggle is on, and
        // the Admin menu explains why its tools are off without a joined session.
        [UnityTest]
        public IEnumerator TheDebugAndAdminMenusStartClosedAndOpenWithTheirTabs()
        {
            PlayModeClient.Session.SignOut();
            yield return PlayModeClient.WaitForContent();
            var loadOperation = ClientSceneLoader.LoadWorldScene(SceneNames.DevelopmentWorld1);
            yield return loadOperation;
            Assert.That(loadOperation.Status, Is.EqualTo(AsyncOperationStatus.Succeeded));
            yield return null;

            var debugMenu = Object.FindAnyObjectByType<TemporaryDebugMenu>();
            var adminMenu = Object.FindAnyObjectByType<TemporaryAdminMenu>();
            Assert.That(debugMenu, Is.Not.Null);
            Assert.That(adminMenu, Is.Not.Null);
            Assert.That(debugMenu.IsOpen, Is.False);
            Assert.That(adminMenu.IsOpen, Is.False);

            debugMenu.SetOpen(true);
            adminMenu.SetOpen(true);
            yield return null;
            Assert.That(debugMenu.IsOpen, Is.True);
            Assert.That(debugMenu.Window.TabCount, Is.EqualTo(5));
            Assert.That(debugMenu.Window.SelectedTab, Is.Zero);
            Assert.That(debugMenu.Overlay.ShowCollision, Is.False);
            Assert.That(debugMenu.Overlay.ShowPath, Is.False);
            var collisionToggle = debugMenu.Window.Root
                .GetComponentsInChildren<UnityEngine.UI.Toggle>(true)
                .Single(toggle => toggle.GetComponentInChildren<TMPro.TMP_Text>().text == "Collision around you");
            Assert.That(collisionToggle.isOn, Is.False);
            collisionToggle.isOn = true;
            Assert.That(debugMenu.Overlay.ShowCollision, Is.True);
            debugMenu.Window.SelectTab(2);
            Assert.That(debugMenu.Window.SelectedTab, Is.EqualTo(2));

            Assert.That(adminMenu.IsOpen, Is.True);
            Assert.That(adminMenu.Window.TabCount, Is.EqualTo(8));
            adminMenu.Window.SelectTab(7);
            Assert.That(adminMenu.Window.Root.GetComponentInChildren<UnityEngine.UI.Slider>(), Is.Not.Null);
            Assert.That(adminMenu.ToolsAvailable, Is.False);
            Assert.That(adminMenu.Window.StatusText, Does.Contain("Join a World"));
            Assert.That(
                adminMenu.Window.Root.GetComponentsInChildren<CanvasGroup>(true).Select(group => group.interactable),
                Has.All.False);

            // The overlay draws only while the Debug menu is open.
            debugMenu.SetOpen(false);
            adminMenu.SetOpen(false);
            Assert.That(debugMenu.Overlay.ShowCollision, Is.False);
            Assert.That(debugMenu.IsOpen, Is.False);
            Assert.That(adminMenu.IsOpen, Is.False);
            collisionToggle.isOn = false;
        }

        [UnityTest]
        public IEnumerator LeavingAWorldSceneReleasesItsAddressablesHandle()
        {
            PlayModeClient.Session.SignOut();
            yield return PlayModeClient.WaitForContent();
            var worldLoad = ClientSceneLoader.LoadWorldScene(SceneNames.DevelopmentWorld1);
            yield return worldLoad;
            Assert.That(worldLoad.Status, Is.EqualTo(AsyncOperationStatus.Succeeded));
            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(SceneNames.DevelopmentWorld1));

            // A built-in scene replaces the World scene, which releases its Addressables handle.
            var loginLoad = SceneManager.LoadSceneAsync(SceneNames.LoginMenu);
            while (!loginLoad.isDone)
            {
                yield return null;
            }

            yield return null;

            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(SceneNames.LoginMenu));
            Assert.That(worldLoad.IsValid(), Is.False);
        }

        [Test]
        public void UnknownWorldSceneIsUnavailable()
        {
            Assert.That(ClientSceneLoader.IsWorldSceneAvailable("NoSuchWorldScene"), Is.False);
            Assert.That(ClientSceneLoader.IsWorldSceneAvailable(SceneNames.LoginMenu), Is.False);
        }

        // The bottom edge of a bottom-anchored panel above the bottom of the screen.
        private static float BottomOf(Component owner, string panelName)
        {
            var panel = owner.GetComponentsInChildren<RectTransform>(true).Single(rect => rect.name == panelName);
            Assert.That((panel.anchorMin.y, panel.pivot.y), Is.EqualTo((0f, 0f)), panelName);
            return panel.anchoredPosition.y;
        }
    }
}
