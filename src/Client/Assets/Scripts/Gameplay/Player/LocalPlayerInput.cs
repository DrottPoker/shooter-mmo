using UnityEngine;
using UnityEngine.InputSystem;

namespace Mmorpg.Client.Gameplay
{
    [DefaultExecutionOrder(-100)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(PlayerInput))]
    public sealed class LocalPlayerInput : MonoBehaviour
    {
        private const string SelectActionName = "Select";
        private const string ContextMenuActionName = "ContextMenu";
        private const string PointerPositionActionName = "PointerPosition";
        private const string CameraOrbitActionName = "CameraOrbit";
        private const string CameraOrbitDeltaActionName = "CameraOrbitDelta";
        private const string CameraRotateActionName = "CameraRotate";
        private const string CameraZoomActionName = "CameraZoom";
        private const string CancelActionName = "Cancel";
        private const string ToggleDebugMenuActionName = "ToggleDebugMenu";
        private const string ToggleAdminMenuActionName = "ToggleAdminMenu";
        private const string ToggleInventoryActionName = "ToggleInventory";
        private const string ToggleCharacterInventoryActionName = "ToggleCharacterInventory";
        private const string ToggleEquipmentInventoryActionName = "ToggleEquipmentInventory";
        private const string ToggleQuestLogActionName = "ToggleQuestLog";
        private const string ToggleAbilitiesActionName = "ToggleAbilities";
        private const string TargetNextActionName = "TargetNext";

        // The keys 1 to 9 and 0 use the ability bar's slots 1 to 10.
        public const int AbilitySlotCount = 10;
        private const string AbilitySlotActionPrefix = "AbilitySlot";

        private PlayerInput playerInput;
        private InputAction selectAction;
        private InputAction contextMenuAction;
        private InputAction pointerPositionAction;
        private InputAction cameraOrbitAction;
        private InputAction cameraOrbitDeltaAction;
        private InputAction cameraRotateAction;
        private InputAction cameraZoomAction;
        private InputAction cancelAction;
        private InputAction toggleDebugMenuAction;
        private InputAction toggleAdminMenuAction;
        private InputAction toggleInventoryAction;
        private InputAction toggleCharacterInventoryAction;
        private InputAction toggleEquipmentInventoryAction;
        private InputAction toggleQuestLogAction;
        private InputAction toggleAbilitiesAction;
        private InputAction targetNextAction;
        private readonly InputAction[] abilitySlotActions = new InputAction[AbilitySlotCount];

        public bool IsConfigured { get; private set; }

        // Left click: run the top option of the world menu for what is under the pointer.
        public bool SelectPressedThisFrame
        {
            get { return IsConfigured && selectAction.WasPressedThisFrame(); }
        }

        // Left button down: a left click that walked keeps steering the walk while it stays down.
        public bool SelectHeld
        {
            get { return IsConfigured && selectAction.IsPressed(); }
        }

        // Right click: open the world menu with every option for what is under the pointer.
        public bool ContextMenuPressedThisFrame
        {
            get { return IsConfigured && contextMenuAction.WasPressedThisFrame(); }
        }

        public Vector2 PointerPosition
        {
            get { return IsConfigured ? pointerPositionAction.ReadValue<Vector2>() : Vector2.zero; }
        }

        public bool CameraOrbitHeld
        {
            get { return IsConfigured && cameraOrbitAction.IsPressed(); }
        }

        public Vector2 CameraOrbitDelta
        {
            get { return IsConfigured ? cameraOrbitDeltaAction.ReadValue<Vector2>() : Vector2.zero; }
        }

        // Arrow keys: x turns the camera around the player and y tilts it.
        public Vector2 CameraRotate
        {
            get { return IsConfigured ? cameraRotateAction.ReadValue<Vector2>() : Vector2.zero; }
        }

        public float CameraZoom
        {
            get { return IsConfigured ? cameraZoomAction.ReadValue<float>() : 0f; }
        }

        public bool CancelPressedThisFrame
        {
            get { return IsConfigured && cancelAction.WasPressedThisFrame(); }
        }

        // F2: the Debug menu.
        public bool ToggleDebugMenuPressedThisFrame
        {
            get { return IsConfigured && toggleDebugMenuAction.WasPressedThisFrame(); }
        }

        // F3: the Admin menu.
        public bool ToggleAdminMenuPressedThisFrame
        {
            get { return IsConfigured && toggleAdminMenuAction.WasPressedThisFrame(); }
        }

        public bool ToggleInventoryPressedThisFrame
        {
            get { return IsConfigured && toggleInventoryAction.WasPressedThisFrame(); }
        }

        public bool ToggleCharacterInventoryPressedThisFrame
        {
            get { return IsConfigured && toggleCharacterInventoryAction.WasPressedThisFrame(); }
        }

        public bool ToggleEquipmentInventoryPressedThisFrame
        {
            get { return IsConfigured && toggleEquipmentInventoryAction.WasPressedThisFrame(); }
        }

        public bool ToggleQuestLogPressedThisFrame
        {
            get { return IsConfigured && toggleQuestLogAction.WasPressedThisFrame(); }
        }

        public bool ToggleAbilitiesPressedThisFrame
        {
            get { return IsConfigured && toggleAbilitiesAction.WasPressedThisFrame(); }
        }

        // Tab: the next hostile in front of the camera becomes the target.
        public bool TargetNextPressedThisFrame
        {
            get { return IsConfigured && targetNextAction.WasPressedThisFrame(); }
        }

        // The name of the action of a slot, AbilitySlot1 to AbilitySlot10, by its zero-based index.
        public static string AbilitySlotActionName(int slotIndex)
        {
            return AbilitySlotActionPrefix + (slotIndex + 1);
        }

        // The key of the slot at a zero-based index was pressed this frame.
        public bool AbilitySlotPressedThisFrame(int slotIndex)
        {
            return IsConfigured
                && slotIndex >= 0
                && slotIndex < AbilitySlotCount
                && abilitySlotActions[slotIndex].WasPressedThisFrame();
        }

        private void Awake()
        {
            playerInput = GetComponent<PlayerInput>();
        }

        private void OnEnable()
        {
            Initialize();
        }

        private void Start()
        {
            if (Initialize())
            {
                return;
            }

            Debug.LogError(
                "LocalPlayerInput requires a PlayerInput actions asset containing "
                + "Select, ContextMenu, PointerPosition, CameraOrbit, CameraOrbitDelta, CameraRotate, "
                + "CameraZoom, Cancel, ToggleDebugMenu, ToggleAdminMenu, ToggleInventory, "
                + "ToggleCharacterInventory, ToggleEquipmentInventory, ToggleQuestLog, ToggleAbilities, TargetNext, and "
                + "AbilitySlot1 to AbilitySlot10 actions.",
                this);
        }

        public bool Initialize()
        {
            if (IsConfigured)
            {
                return true;
            }

            if (playerInput == null)
            {
                playerInput = GetComponent<PlayerInput>();
            }

            IsConfigured = TryBindActions();
            return IsConfigured;
        }

        private bool TryBindActions()
        {
            if (playerInput == null || playerInput.actions == null)
            {
                return false;
            }

            var actions = playerInput.actions;
            selectAction = actions.FindAction(SelectActionName, false);
            contextMenuAction = actions.FindAction(ContextMenuActionName, false);
            pointerPositionAction = actions.FindAction(PointerPositionActionName, false);
            cameraOrbitAction = actions.FindAction(CameraOrbitActionName, false);
            cameraOrbitDeltaAction = actions.FindAction(CameraOrbitDeltaActionName, false);
            cameraRotateAction = actions.FindAction(CameraRotateActionName, false);
            cameraZoomAction = actions.FindAction(CameraZoomActionName, false);
            cancelAction = actions.FindAction(CancelActionName, false);
            toggleDebugMenuAction = actions.FindAction(ToggleDebugMenuActionName, false);
            toggleAdminMenuAction = actions.FindAction(ToggleAdminMenuActionName, false);
            toggleInventoryAction = actions.FindAction(ToggleInventoryActionName, false);
            toggleCharacterInventoryAction = actions.FindAction(
                ToggleCharacterInventoryActionName,
                false);
            toggleEquipmentInventoryAction = actions.FindAction(
                ToggleEquipmentInventoryActionName,
                false);
            toggleQuestLogAction = actions.FindAction(ToggleQuestLogActionName, false);
            toggleAbilitiesAction = actions.FindAction(ToggleAbilitiesActionName, false);
            targetNextAction = actions.FindAction(TargetNextActionName, false);
            var hasAbilitySlots = true;
            for (var index = 0; index < AbilitySlotCount; index++)
            {
                abilitySlotActions[index] = actions.FindAction(AbilitySlotActionName(index), false);
                hasAbilitySlots = hasAbilitySlots && abilitySlotActions[index] != null;
            }

            return hasAbilitySlots
                && selectAction != null
                && contextMenuAction != null
                && pointerPositionAction != null
                && cameraOrbitAction != null
                && cameraOrbitDeltaAction != null
                && cameraRotateAction != null
                && cameraZoomAction != null
                && cancelAction != null
                && toggleDebugMenuAction != null
                && toggleAdminMenuAction != null
                && toggleInventoryAction != null
                && toggleCharacterInventoryAction != null
                && toggleEquipmentInventoryAction != null
                && toggleQuestLogAction != null
                && toggleAbilitiesAction != null
                && targetNextAction != null;
        }
    }
}
