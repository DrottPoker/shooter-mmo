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
        private const string ToggleSocialActionName = "ToggleSocial";
        private const string TargetNextActionName = "TargetNext";

        // The keys 1 to 9 and 0 use the ability bar's slots 1 to 10, and Shift with them the
        // action bar's slots 1 to 10.
        public const int AbilitySlotCount = 10;
        public const int ActionSlotCount = 10;
        private const string AbilitySlotActionPrefix = "AbilitySlot";
        private const string ActionSlotActionPrefix = "ActionSlot";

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
        private InputAction toggleSocialAction;
        private InputAction targetNextAction;
        private readonly InputAction[] abilitySlotActions = new InputAction[AbilitySlotCount];
        private readonly InputAction[] actionSlotActions = new InputAction[ActionSlotCount];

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

        public bool ToggleSocialPressedThisFrame
        {
            get { return IsConfigured && toggleSocialAction.WasPressedThisFrame(); }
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

        // The name of the action of an action bar slot, ActionSlot1 to ActionSlot10, by its
        // zero-based index.
        public static string ActionSlotActionName(int slotIndex)
        {
            return ActionSlotActionPrefix + (slotIndex + 1);
        }

        // The key of the ability bar's slot at a zero-based index was pressed this frame without
        // Shift. The plain digit's binding also fires while Shift is held, and then the digit is
        // only the action bar's.
        public bool AbilitySlotPressedThisFrame(int slotIndex)
        {
            if (!IsConfigured || slotIndex < 0 || slotIndex >= AbilitySlotCount)
            {
                return false;
            }

            var action = abilitySlotActions[slotIndex];
            return CountsAsAbilityPress(
                action.WasPressedThisFrame(),
                action.activeControl?.device as Keyboard ?? Keyboard.current);
        }

        // Shift and the key of the action bar's slot at a zero-based index were pressed this frame.
        public bool ActionSlotPressedThisFrame(int slotIndex)
        {
            return IsConfigured
                && slotIndex >= 0
                && slotIndex < ActionSlotCount
                && actionSlotActions[slotIndex].WasPressedThisFrame();
        }

        // A digit's press counts for the ability bar only while Shift is up on the keyboard that
        // pressed it.
        internal static bool CountsAsAbilityPress(bool digitPressed, Keyboard keyboard)
        {
            return digitPressed && (keyboard == null || !keyboard.shiftKey.isPressed);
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
                + "ToggleCharacterInventory, ToggleEquipmentInventory, ToggleQuestLog, ToggleAbilities, ToggleSocial, TargetNext, "
                + "AbilitySlot1 to AbilitySlot10, and ActionSlot1 to ActionSlot10 actions.",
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
            toggleSocialAction = actions.FindAction(ToggleSocialActionName, false);
            targetNextAction = actions.FindAction(TargetNextActionName, false);
            var hasAbilitySlots = true;
            for (var index = 0; index < AbilitySlotCount; index++)
            {
                abilitySlotActions[index] = actions.FindAction(AbilitySlotActionName(index), false);
                hasAbilitySlots = hasAbilitySlots && abilitySlotActions[index] != null;
            }

            for (var index = 0; index < ActionSlotCount; index++)
            {
                actionSlotActions[index] = actions.FindAction(ActionSlotActionName(index), false);
                hasAbilitySlots = hasAbilitySlots && actionSlotActions[index] != null;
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
                && toggleSocialAction != null
                && targetNextAction != null;
        }
    }
}
