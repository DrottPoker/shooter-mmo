using System;
using System.Collections;
using System.Linq;
using System.Text.RegularExpressions;
using Mmorpg.Client.Api;
using Mmorpg.Client.App;
using Mmorpg.Client.Core;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Items;
using Mmorpg.Client.Ui;
using Mmorpg.WorldData.Text;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Mmorpg.Client.Tests.PlayMode
{
    // Draws the LoginMenu and CharacterSelect screens without a DirectoryService.
    public sealed class AccountEntryScreensPlayModeTests
    {
        // Port 9 refuses connections, so no request can reach a real DirectoryService.
        private const string UnreachableDirectoryServiceUrl = "http://127.0.0.1:9";
        private const float RequestWaitSeconds = 15f;

        private IDisposable directoryService;

        [SetUp]
        public void SetUp()
        {
            PlayModeClient.Session.SignOut();
            directoryService = PlayModeClient.UseDirectoryService(UnreachableDirectoryServiceUrl);
        }

        [TearDown]
        public void TearDown()
        {
            PlayModeClient.Session.SignOut();
            directoryService.Dispose();
        }

        [UnityTest]
        public IEnumerator ARefreshInstallsOnlyACompleteSetAtCharacterSelect()
        {
            yield return PlayModeClient.WaitForContent();
            var bootstrap = UnityEngine.Object.FindAnyObjectByType<ClientBootstrap>();
            var original = bootstrap.ContentReport;
            var restore = new ClientContentReport(original.Files, null, null, null);
            var inventory = bootstrap.GetComponent<InventoryClientController>();
            var before = inventory.State.Catalog;
            var ui = original.Files.Single(file => file.Kind == ClientContentKinds.TextTable && file.Id == "ui");
            var document = JsonUtility.FromJson<TextTableJsonDocument>(ui.Text);
            const string key = "ui/login/checking-content";
            document.entries.Single(entry => entry.key == key).text = "Checking a new set";
            var table = document.ToRuntime();
            TextTable.Stamp(table);
            document.revision = table.Revision;
            var updated = new ClientContentFile(
                ui.Kind, ui.Id, ui.Locale, table.Revision, ClientContentSource.Downloaded, JsonUtility.ToJson(document));
            var files = original.Files.Select(file => file == ui ? updated : file).ToArray();
            var candidate = new ClientContentReport(files, null, null, null);

            yield return LoadScene(SceneNames.LoginMenu);
            Assert.That(bootstrap.TryInstallContent(candidate, out _), Is.False);
            PlayModeClient.Session.SignIn(new AuthResponse
            {
                accountId = Guid.NewGuid().ToString(),
                username = "refresh_probe",
                sessionToken = "unreachable-token"
            });
            LogAssert.Expect(LogType.Error, new Regex("API request failed: network_error"));
            yield return LoadScene(SceneNames.CharacterSelect);
            var panel = UnityEngine.Object.FindAnyObjectByType<CharacterSelectPanel>();
            yield return WaitUntilIdle(() => panel.IsBusy);

            var partial = new ClientContentReport(
                files.Where(file => file.Kind != ClientContentKinds.AbilityCatalog).ToArray(), null, null, null);
            Assert.That(bootstrap.TryInstallContent(partial, out _), Is.False);
            Assert.That(bootstrap.TryInstallContent(new ClientContentReport(
                files, ClientContentReport.UnavailableCode, "Offline", null), out _), Is.False);
            Assert.That(bootstrap.ContentReport, Is.SameAs(original));
            Assert.That(inventory.State.Catalog, Is.SameAs(before));
            Assert.That(before.Texts.Get(key), Does.Not.Contain("Checking a new set"));

            try
            {
                Assert.That(bootstrap.TryInstallContent(candidate, out var error), Is.True, error);
                Assert.That(bootstrap.Session.ContentRevision, Is.EqualTo(candidate.Revision));
                Assert.That(candidate.Revision, Is.Not.EqualTo(original.Revision));
                Assert.That(inventory.State.Catalog.Texts.Get(key), Does.Contain("Checking a new set"));
            }
            finally
            {
                Assert.That(bootstrap.TryInstallContent(restore, out var restoreError), Is.True, restoreError);
            }

            Assert.That(bootstrap.Session.ContentRevision, Is.EqualTo(original.Revision));
        }

        [UnityTest]
        public IEnumerator EnterWorldCoversSelectionUntilTheContentCheckFailsAndAllowsAnotherAttempt()
        {
            PlayModeClient.Session.SignIn(new AuthResponse
            {
                accountId = Guid.NewGuid().ToString(),
                username = "join_probe",
                sessionToken = "unreachable-token"
            });
            LogAssert.Expect(LogType.Error, new Regex("API request failed: network_error"));
            yield return LoadScene(SceneNames.CharacterSelect);
            var panel = UnityEngine.Object.FindAnyObjectByType<CharacterSelectPanel>();
            yield return WaitUntilIdle(() => panel.IsBusy);
            var loading = UnityEngine.Object.FindAnyObjectByType<ShardLoadingScreen>();
            var texts = BundledTexts();
            var shard = Shard("Local Shard", true);
            panel.State.SetCharacters(new[] { Character("Mira") }, null);
            panel.State.SetShards(new[] { shard }, null);

            for (var attempt = 0; attempt < 2; attempt++)
            {
                LogAssert.Expect(LogType.Error, new Regex("API request failed: 409 content_unavailable"));
                panel.BeginJoin();
                panel.BeginJoin();
                Assert.That(panel.IsBusy, Is.True);
                Assert.That(loading.IsVisible, Is.True);
                var canvas = Page(loading, "ShardLoadingCanvas").GetComponent<Canvas>();
                Assert.That(canvas.sortingOrder, Is.GreaterThan(UiLayers.SortingOrder(UiLayer.DeathOverlay)));
                Assert.That(canvas.GetComponent<GraphicRaycaster>(), Is.Not.Null);
                AssertEntryFrame(canvas, "Destination");
                Assert.That(Page(canvas, "Heading").GetComponent<TMP_Text>().text, Is.EqualTo(shard.displayName));
                Assert.That(canvas.GetComponentsInChildren<TMP_Text>().Select(text => text.text),
                    Does.Contain(texts.Get("ui/login/checking-content")));

                loading.SetDownload("Downloading", 1, 4);
                Assert.That(((RectTransform)Page(canvas, "Progress").transform).anchorMax.x, Is.EqualTo(0.25f));
                yield return WaitUntilIdle(() => panel.IsBusy);
                Assert.That(loading.IsVisible, Is.False);
                Assert.That(canvas == null, Is.True);
                Assert.That(panel.StatusText, Is.EqualTo(texts.Get("message/content_unavailable")));
                Assert.That(PlayModeClient.Session.ActiveSimulationSession, Is.Null);
                Assert.That(panel.State.SelectedShard, Is.SameAs(shard));
                Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(SceneNames.CharacterSelect));
            }
        }

        [UnityTest]
        public IEnumerator LoginShowsWhyAnUnansweredRequestFailedAndEnablesTheFormAgain()
        {
            yield return LoadScene(SceneNames.LoginMenu);
            var panel = UnityEngine.Object.FindAnyObjectByType<LoginMenuPanel>();
            Assert.That(panel, Is.Not.Null);
            Assert.That(panel.IsRegistering, Is.False);
            Assert.That(VisibleFields(panel), Has.Length.EqualTo(2), "Log In asks for a login and a password.");
            Assert.That(UnityEngine.Object.FindObjectsByType<EventSystem>(FindObjectsInactive.Exclude), Has.Length.EqualTo(1));

            AssertEntryFrame(panel, "LoginCard");
            var loginFields = VisibleFields(panel);
            Assert.That(loginFields[1].contentType, Is.EqualTo(TMP_InputField.ContentType.Password));
            var tabs = panel.GetComponentsInChildren<Button>().Where(b => b.transform.Find("Underline") != null).ToArray();
            Assert.That(tabs, Has.Length.EqualTo(2));
            Assert.That(tabs[0].transform.Find("Underline").gameObject.activeSelf, Is.True);
            var tabPosition = tabs[1].transform.position;
            tabs[1].onClick.Invoke();
            Assert.That(panel.IsRegistering, Is.True);
            Assert.That(tabs[0].transform.Find("Underline").gameObject.activeSelf, Is.False);
            Assert.That(tabs[1].transform.Find("Underline").gameObject.activeSelf, Is.True);
            Assert.That(VisibleFields(panel), Has.Length.EqualTo(3), "Create Account asks for an email, a username, and a password.");
            AssertEntryFrame(panel, "LoginCard");
            Assert.That(Vector3.Distance(tabs[1].transform.position, tabPosition), Is.LessThan(1f));
            tabs[0].onClick.Invoke();
            Assert.That(VisibleFields(panel), Is.EqualTo(loginFields));

            LogAssert.Expect(LogType.Error, new Regex("Login failed: network_error"));
            panel.Submit();
            Assert.That(panel.IsBusy, Is.True);
            Assert.That(panel.GetComponentInChildren<CanvasGroup>().interactable, Is.False);
            yield return WaitUntilIdle(() => panel.IsBusy);

            Assert.That(
                panel.StatusText,
                Is.EqualTo(BundledTexts().Format(
                    "ui/login/service-unreachable",
                    MessageArgument.Text("url", UnreachableDirectoryServiceUrl),
                    MessageArgument.Text("code", "network_error"))));
            Assert.That(panel.GetComponentInChildren<CanvasGroup>().interactable, Is.True);
            Assert.That(PlayModeClient.Session.IsAuthenticated, Is.False);
            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(SceneNames.LoginMenu));
        }

        [UnityTest]
        public IEnumerator CharacterSelectShowsCreationWithoutCharactersAndTheShardsOtherwise()
        {
            PlayModeClient.Session.SignIn(new AuthResponse
            {
                accountId = Guid.NewGuid().ToString(),
                username = "screen_probe",
                sessionToken = "unreachable-token"
            });
            LogAssert.Expect(LogType.Error, new Regex("API request failed: network_error"));
            yield return LoadScene(SceneNames.CharacterSelect);
            var panel = UnityEngine.Object.FindAnyObjectByType<CharacterSelectPanel>();
            Assert.That(panel, Is.Not.Null);
            yield return WaitUntilIdle(() => panel.IsBusy);
            var texts = BundledTexts();
            Assert.That(
                panel.StatusText,
                Is.EqualTo(texts.Format(
                    "ui/login/service-unreachable",
                    MessageArgument.Text("url", UnreachableDirectoryServiceUrl),
                    MessageArgument.Text("code", "network_error"))));

            var state = panel.State;
            state.SetShards(new[] { Shard("local-shard-1", true), Shard("local-shard-2", false) }, null);
            state.SetCreationLook(new CharacterCreationLook(Catalog()));
            state.SetCharacters(new CharacterResponse[0], null);
            yield return null;

            AssertEntryFrame(panel, "Selection");
            var createPage = Page(panel, "CreatePage");
            Assert.That(createPage.activeInHierarchy, Is.True);
            Assert.That(Page(panel, "CharactersCard").activeInHierarchy, Is.False);
            Assert.That(Page(panel, "EnterPage").activeInHierarchy, Is.False);
            Assert.That(ButtonLabels(createPage), Does.Contain("Human Male").And.Contain("Human Female"));
            Assert.That(
                ButtonLabels(createPage),
                Does.Not.Contain(texts.Get("ui/common/cancel")),
                "Without a character there is nothing to go back to.");
            var nameField = createPage.GetComponentInChildren<TMP_InputField>();
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(nameField.gameObject));

            var first = Character("Mira");
            var second = Character("Torvald");
            state.SetCharacters(new[] { first, second }, second.id);
            yield return null;

            var enterPage = Page(panel, "EnterPage");
            Assert.That(enterPage.activeInHierarchy, Is.True);
            Assert.That(createPage.activeInHierarchy, Is.False);
            Assert.That(PlayModeClient.Session.SelectedCharacter, Is.SameAs(state.SelectedCharacter));
            Assert.That(state.SelectedCharacter.id, Is.EqualTo(second.id));
            Assert.That(PlayModeClient.Session.SelectedShard.id, Is.EqualTo("local-shard-1"));

            var shardRows = Rows(enterPage);
            Assert.That(shardRows.Select(row => row.interactable), Is.EqualTo(new[] { true, false }), "An offline shard cannot be chosen.");
            var roster = Page(panel, "CharactersCard");
            Assert.That(roster.activeInHierarchy, Is.True);
            var characters = Rows(roster);
            Assert.That(characters, Has.Length.EqualTo(2));
            Assert.That(Selected(characters), Is.EqualTo(new[] { false, true }));
            Assert.That(Selected(shardRows), Is.EqualTo(new[] { true, false }));
            characters[0].onClick.Invoke();
            Assert.That(Rows(roster), Is.EqualTo(characters), "Keep the double-click targets.");
            Assert.That(Selected(characters), Is.EqualTo(new[] { true, false }));
            Assert.That(state.SelectedCharacter.id, Is.EqualTo(first.id));
            Canvas.ForceUpdateCanvases();
            var rosterRect = (RectTransform)roster.transform;
            var worldRect = (RectTransform)Page(panel, "WorldCard").transform;
            Assert.That(rosterRect.rect.xMax + rosterRect.localPosition.x,
                Is.LessThan(worldRect.rect.xMin + worldRect.localPosition.x));
            Assert.That(rosterRect.rect.width, Is.GreaterThan(300f));
            Assert.That(worldRect.rect.width, Is.GreaterThan(400f));
            var enterWorld = enterPage.GetComponentsInChildren<Button>().Single(button => Label(button) == texts.Get("ui/characters/enter-world"));
            Assert.That(enterWorld.interactable, Is.True);

            var selection = (RectTransform)Page(panel, "Selection").transform;
            var shortHeight = selection.rect.height;
            state.SetShards(Enumerable.Range(1, 9).Select(i => Shard("local-shard-" + i, true)).ToArray(), null);
            yield return null;
            AssertEntryFrame(panel, "Selection");
            Assert.That(selection.rect.height, Is.GreaterThan(shortHeight));
            var scroll = Page(panel, "ShardList").GetComponent<ScrollRect>();
            Assert.That(scroll.content.rect.height, Is.GreaterThan(scroll.viewport.rect.height));

            state.SetShards(new[] { Shard("local-shard-1", false) }, null);
            yield return null;
            Assert.That(enterWorld.interactable, Is.False);
            Assert.That(
                enterPage.GetComponentsInChildren<TMP_Text>().Select(text => text.text),
                Does.Contain(texts.Get("ui/characters/no-shard-online")));
        }

        [UnityTest]
        public IEnumerator ThePreviewFollowsTheLatestCharacterAndLiveCreationChoices()
        {
            PlayModeClient.Session.SignIn(new AuthResponse
            {
                accountId = Guid.NewGuid().ToString(),
                username = "preview_probe",
                sessionToken = "unreachable-token"
            });
            LogAssert.Expect(LogType.Error, new Regex("API request failed: network_error"));
            yield return LoadScene(SceneNames.CharacterSelect);
            var panel = UnityEngine.Object.FindAnyObjectByType<CharacterSelectPanel>();
            yield return WaitUntilIdle(() => panel.IsBusy);

            var stage = panel.GetComponentInChildren<CharacterPreview>();
            var area = Page(panel, "CharacterPreview");
            var state = panel.State;
            var saved = Character("Torvald");
            saved.preview = new CharacterPreviewResponse
            {
                choices = new[] { new CharacterAppearanceChoiceRequest { kind = "face", option = "Clean" } },
                headwearLowered = true,
                equipment = new[]
                {
                    new CharacterPreviewItemResponse { equipmentSlotId = "head", definitionId = "clothing.wool_hood" },
                    new CharacterPreviewItemResponse { equipmentSlotId = "main_hand", definitionId = "weapon.iron_sword" }
                }
            };
            var legacy = Character("Mira");
            state.SetCreationLook(new CharacterCreationLook(Catalog()));
            state.SetCharacters(new[] { saved, legacy }, saved.id);
            yield return WaitForFace(stage, "Clean");
            Assert.That(stage.Body.Look.HasGarment("WoolHoodDown"), Is.True);
            Assert.That(stage.Body.Look.HasAttachment("IronSword"), Is.True);
            Assert.That(area.activeSelf, Is.EqualTo(stage.Texture != null));
            Assert.That(area.GetComponentInChildren<RawImage>(true).texture, Is.SameAs(stage.Texture));
            if (stage.Texture != null)
            {
                Canvas.ForceUpdateCanvases();
                var size = ((RectTransform)area.transform).rect.size;
                Assert.That(size.x, Is.EqualTo(size.y).Within(1f));
                Assert.That(stage.Texture.width, Is.EqualTo(stage.Texture.height));
            }

            state.SetCreating(true);
            yield return WaitForFace(stage, "Stubble");
            Assert.That(stage.Body.Look.Garments, Is.Empty);
            Assert.That(stage.Body.Look.Attachments, Is.Empty);
            var drag = area.GetComponentInChildren<CharacterPreviewDrag>(true);
            drag.OnDrag(new PointerEventData(EventSystem.current) { delta = new Vector2(-40f, 0f) });
            Page(panel, "LookList").GetComponentsInChildren<Button>().Last().onClick.Invoke();
            yield return WaitForFace(stage, "Clean");
            Assert.That(stage.Yaw, Is.EqualTo(40f * CharacterPreviewDrag.DegreesPerPixel).Within(0.01f));

            var female = Page(panel, "CreatePage").GetComponentsInChildren<Button>()
                .Single(button => Label(button) == "Human Female");
            female.onClick.Invoke();
            yield return WaitForFace(stage, "Blush");
            state.SetCreating(false);
            state.SelectCharacter(legacy.id);
            Assert.That(area.activeSelf, Is.False);
            Assert.That(stage.Visible, Is.False);
            state.SelectCharacter(saved.id);
            yield return WaitForFace(stage, "Clean");
            Assert.That(stage.Body.Look.HasAttachment("IronSword"), Is.True);
        }

        private static IEnumerator WaitForFace(CharacterPreview stage, string face)
        {
            var deadline = Time.realtimeSinceStartup + RequestWaitSeconds;
            while (stage.Body == null || stage.Body.Look.OptionFor(CharacterLooks.FaceSlot) != face)
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "Missing preview face " + face);
                yield return null;
            }
        }

        private static bool[] Selected(Button[] rows)
        {
            return rows.Select(row => row.transform.Find("SelectionEdge").gameObject.activeSelf).ToArray();
        }

        private static void AssertEntryFrame(Component panel, string name)
        {
            Canvas.ForceUpdateCanvases();
            var landscape = Page(panel, "Landscape").GetComponent<Image>();
            Assert.That(landscape.sprite, Is.Not.Null);
            Assert.That(landscape.raycastTarget, Is.False);
            var screen = (RectTransform)landscape.transform.parent;
            var cover = landscape.rectTransform.rect;
            Assert.That(cover.width, Is.GreaterThanOrEqualTo(screen.rect.width - 1f));
            Assert.That(cover.height, Is.GreaterThanOrEqualTo(screen.rect.height - 1f));
            Assert.That(cover.width / cover.height,
                Is.EqualTo(landscape.sprite.rect.width / landscape.sprite.rect.height).Within(0.01f));
            var frame = (RectTransform)Page(panel, name).transform;
            Assert.That(frame.Find("Crest").GetComponent<Image>().raycastTarget, Is.False);
            var corners = new Vector3[4];
            frame.GetWorldCorners(corners);
            foreach (var corner in corners)
            {
                Assert.That(screen.rect.Contains(screen.InverseTransformPoint(corner)), Is.True, name);
            }
        }

        // The texts the screens show: the tables that the client configuration lists.
        private static TextCatalog BundledTexts()
        {
            var config = ClientConfig.Load(out var handle);
            try
            {
                Assert.That(ClientTexts.TryLoad(config.TextTables.Select(asset => asset.text).ToArray(), out var texts, out var error), Is.True, error);
                return texts;
            }
            finally
            {
                ClientAssets.Release(handle);
            }
        }

        private static IEnumerator LoadScene(string sceneName)
        {
            yield return PlayModeClient.WaitForContent();
            var load = SceneManager.LoadSceneAsync(sceneName);
            while (!load.isDone)
            {
                yield return null;
            }

            // Start builds the screen on the next frame.
            yield return null;
        }

        private static IEnumerator WaitUntilIdle(Func<bool> busy)
        {
            var deadline = Time.realtimeSinceStartup + RequestWaitSeconds;
            while (busy() && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            Assert.That(busy(), Is.False, "The request did not end.");
            yield return null;
        }

        private static TMP_InputField[] VisibleFields(Component panel)
        {
            return panel.GetComponentsInChildren<TMP_InputField>().Where(field => field.gameObject.activeInHierarchy).ToArray();
        }

        private static GameObject Page(Component panel, string name)
        {
            return panel.GetComponentsInChildren<Transform>(true).Single(child => child.name == name).gameObject;
        }

        private static Button[] Rows(GameObject parent)
        {
            return parent.GetComponentsInChildren<Button>().Where(button => button.name == "ListRow").ToArray();
        }

        private static string[] ButtonLabels(GameObject parent)
        {
            return parent.GetComponentsInChildren<Button>().Select(Label).ToArray();
        }

        private static string Label(Button button)
        {
            var text = button.GetComponentInChildren<TMP_Text>();
            return text != null ? text.text : string.Empty;
        }

        private static CharacterResponse Character(string name)
        {
            return new CharacterResponse { id = Guid.NewGuid().ToString(), name = name, bodyModel = "Human_Male", currency = 100 };
        }

        private static ShardResponse Shard(string id, bool online)
        {
            return new ShardResponse
            {
                id = id,
                displayName = id,
                worldId = "development-world-2",
                regionCode = "LOCAL",
                fleetDisplayName = "Local Development",
                isOnline = online,
                activePlayers = 0,
                capacity = 100
            };
        }

        private static CharacterAppearanceCatalogResponse Catalog()
        {
            return new CharacterAppearanceCatalogResponse
            {
                kinds = new[] { new CharacterAppearanceKindResponse { id = "face", required = true } },
                bodyModels = new[]
                {
                    new CharacterBodyModelResponse
                    {
                        id = "Human_Male",
                        offers = new[] { new CharacterAppearanceOfferResponse { kind = "face", slot = string.Empty, options = new[] { "Stubble", "Clean" } } }
                    },
                    new CharacterBodyModelResponse
                    {
                        id = "Human_Female",
                        offers = new[] { new CharacterAppearanceOfferResponse { kind = "face", slot = string.Empty, options = new[] { "Blush" } } }
                    },
                },
            };
        }
    }
}
