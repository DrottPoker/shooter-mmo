using System;
using Mmorpg.Client.Api;
using Mmorpg.Client.Core;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Items;
using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Items.Presentation;
using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // One stage for the roster and the creation form. Only the current request can dress the
    // body, even when assets for a previous selection finish loading later.
    internal sealed class CharacterSelectionPreview : IDisposable
    {
        private readonly CharacterPreview stage;
        private readonly RectTransform slot;
        private readonly RectTransform area;
        private readonly RectTransform panel;
        private readonly PlayerBodyContent content = new PlayerBodyContent();
        private readonly PlayerBodyMeshes meshes;
        private readonly PlayerBodyMaterials materials;
        private IAssetLoad models;
        private CharacterResponse selected;
        private bool creating;
        private string bodyModel;
        private BodyLook look;
        private PlayerBodyModels.Model model;
        private PlayerBodyContent.Needs needs;
        private PlayerBodyMeshes.Combined mesh;

        public CharacterSelectionPreview(Transform parent, RectTransform controls, RectTransform selection, UiTheme theme)
        {
            panel = selection;
            meshes = new PlayerBodyMeshes(true, content);
            materials = new PlayerBodyMaterials(content);
            stage = CharacterPreview.Create(parent, 1024, 1024);

            // Keep the square camera image inside the free space left of either panel width.
            slot = UiFactory.Create("PreviewSlot", controls);
            area = UiFactory.Create("CharacterPreview", slot);
            var fitter = area.gameObject.AddComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fitter.aspectRatio = 1f;
            area.gameObject.SetActive(false);

            if (theme != null && theme.Pedestal != null)
            {
                var pedestal = UiFactory.Image(area, "Pedestal", theme.Pedestal, Color.white).rectTransform;
                UiFactory.Stretch(pedestal, new Vector2(0.27f, 0.01f), new Vector2(0.73f, 0.157f),
                    Vector2.zero, Vector2.zero);
            }

            var figure = UiFactory.Create("Figure", area).gameObject.AddComponent<RawImage>();
            UiFactory.Fill(figure.rectTransform);
            figure.texture = stage.Texture;
            figure.gameObject.AddComponent<CharacterPreviewDrag>().Preview = stage;
        }

        public void Select(CharacterResponse character)
        {
            if (!creating && selected == character)
            {
                return;
            }

            Hide();
            selected = character;
            creating = false;
            Request(character?.bodyModel, character?.preview?.choices);
        }

        public void Create(CharacterAppearanceRequest appearance)
        {
            if (!creating || appearance == null || appearance.bodyModel != bodyModel)
            {
                Hide();
            }

            selected = null;
            creating = true;
            Request(appearance?.bodyModel, appearance?.choices);
        }

        private void Request(string name, CharacterAppearanceChoiceRequest[] choices)
        {
            UiFactory.Stretch(slot, new Vector2(0f, 0.5f), new Vector2(panel.anchorMin.x, 0.5f),
                new Vector2(0f, -384f), new Vector2(-panel.rect.width * 0.5f, 384f));
            model = null;
            mesh = null;
            bodyModel = name;
            look = null;
            if (string.IsNullOrEmpty(name) || choices == null)
            {
                Hide();
                return;
            }

            if (models == null && !ClientAssets.TryStartLoad<PlayerBodyModels>(
                    ClientAddresses.PlayerBodyModels, out models, out _))
            {
                Hide();
                return;
            }

            look = CharacterLooks.LookOf(Array.ConvertAll(choices, choice => choice == null ? null :
                new RealtimeAppearanceChoice(choice.kind, choice.slot, choice.option)));
        }

        public void Update()
        {
            content.Update();
            meshes.Update();
            materials.Update();
            if (look == null || !models.IsDone)
            {
                return;
            }

            if (model == null && !PrepareLook())
            {
                Hide();
                return;
            }

            if (!content.Want(needs))
            {
                return;
            }

            if (mesh == null || mesh.Forgotten)
            {
                if (needs.HasFailure)
                {
                    Hide();
                    return;
                }

                mesh = meshes.Want(model.Body, look);
            }

            meshes.Touch(mesh);
            if (!mesh.IsReady)
            {
                return;
            }

            if (mesh.Mesh == null)
            {
                Hide();
                return;
            }

            stage.Show(model, look, meshes, materials);
            stage.Visible = true;
            area.gameObject.SetActive(stage.Visible);
            look = null;
        }

        private bool PrepareLook()
        {
            var catalog = models.Result as PlayerBodyModels;
            model = catalog != null ? catalog.NamedOrDefault(bodyModel) : null;
            if (model == null || model.Name != bodyModel || model.Body == null || model.Body.Catalog == null)
            {
                return false;
            }

            var worn = selected?.preview?.equipment ?? Array.Empty<CharacterPreviewItemResponse>();
            ItemPresentationCatalogIndex presentation = null;
            if (worn.Length > 0 && (Array.Exists(worn, item => item == null) ||
                !ItemPresentationCatalogLoader.TryLoadOnce(out presentation, out _)))
            {
                return false;
            }

            var items = Array.ConvertAll(worn, item => new EquippedItem(item.equipmentSlotId, item.definitionId));
            look = EquipmentGarments.Dress(look, model.Body.Catalog, items, presentation,
                selected?.preview?.headwearLowered == true);
            needs = PlayerBodyContent.NeedsOf(model.Body.Catalog, look);
            return true;
        }

        private void Hide()
        {
            look = null;
            stage.Visible = false;
            stage.Yaw = 0f;
            area.gameObject.SetActive(false);
        }

        public void Dispose()
        {
            if (stage != null && stage.Body != null)
            {
                stage.Body.ReleaseShared();
            }

            materials.Dispose();
            meshes.Dispose();
            content.Dispose();
            models?.Release();
        }
    }
}
