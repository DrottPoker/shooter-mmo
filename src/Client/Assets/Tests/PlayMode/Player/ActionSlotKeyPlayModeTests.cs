using Mmorpg.Client.Gameplay;
using NUnit.Framework;
using Unity.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Mmorpg.Client.Tests.PlayMode
{
    // The keys of both bars as a player presses them, through the checked-in actions on a
    // PlayerInput: Shift held and then a digit is the action slot and never the ability slot, a
    // plain digit is the ability slot and never the action slot, and a digit held before Shift
    // is neither. The Input System's own fixture runs each test on an input system of its own
    // with a keyboard of the test's own and restores the Editor's devices and settings after it.
    public sealed class ActionSlotKeyPlayModeTests : InputTestFixture
    {
        private const string InputActionsPath = "Assets/Input/PlayerControls.inputactions";

        private NativeLeakDetectionMode leakDetection;
        private Keyboard keyboard;
        private InputActionAsset actions;
        private GameObject player;
        private LocalPlayerInput input;

        public override void Setup()
        {
            // The fixture turns on the full leak detection and leaves it on.
            leakDetection = NativeLeakDetection.Mode;
            base.Setup();
            keyboard = InputSystem.AddDevice<Keyboard>();
#if UNITY_EDITOR
            var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<InputActionAsset>(InputActionsPath);
#else
            InputActionAsset asset = null;
#endif
            Assert.That(asset, Is.Not.Null, InputActionsPath);

            // A copy, so the test never enables the checked-in asset's actions.
            actions = Object.Instantiate(asset);
            player = new GameObject("ActionSlotKeys");
            player.SetActive(false);
            var playerInput = player.AddComponent<PlayerInput>();
            playerInput.actions = actions;
            playerInput.defaultActionMap = "Player";
            playerInput.notificationBehavior = PlayerNotifications.InvokeCSharpEvents;
            input = player.AddComponent<LocalPlayerInput>();
            player.SetActive(true);
            Assert.That(input.Initialize(), Is.True);
        }

        public override void TearDown()
        {
            Object.DestroyImmediate(player);
            Object.DestroyImmediate(actions);
            base.TearDown();
            NativeLeakDetection.Mode = leakDetection;
        }

        [Test]
        public void ShiftHeldAndThenADigitPressesTheActionSlotOnly()
        {
            foreach (var shift in new[] { keyboard.leftShiftKey, keyboard.rightShiftKey })
            {
                Press(shift);
                Assert.That(Pressed(0), Is.EqualTo((false, false)), "Shift alone presses no slot.");
                Press(keyboard.digit1Key);
                Assert.That(Pressed(0), Is.EqualTo((false, true)), shift.name);
                Assert.That(Pressed(1), Is.EqualTo((false, false)), "Only the digit's slot.");
                Release(keyboard.digit1Key);
                Release(shift);
            }

            Press(keyboard.leftShiftKey);
            Press(keyboard.digit0Key);
            Assert.That(Pressed(9), Is.EqualTo((false, true)), "Shift+0 is the tenth slot.");
            Release(keyboard.digit0Key);
            Release(keyboard.leftShiftKey);
        }

        [Test]
        public void APlainDigitPressesTheAbilitySlotOnly()
        {
            Press(keyboard.digit1Key);
            Assert.That(Pressed(0), Is.EqualTo((true, false)));
            Release(keyboard.digit1Key);
            Assert.That(Pressed(0), Is.EqualTo((false, false)), "A release presses nothing.");
        }

        [Test]
        public void ADigitHeldBeforeShiftPressesNoActionSlot()
        {
            Press(keyboard.digit1Key);
            Assert.That(Pressed(0), Is.EqualTo((true, false)), "The digit alone is the ability slot.");
            Press(keyboard.leftShiftKey);
            Assert.That(Pressed(0), Is.EqualTo((false, false)), "Shift after the digit presses neither slot.");
            Release(keyboard.leftShiftKey);
            Release(keyboard.digit1Key);
        }

        // Whether the slot's key of the ability bar and of the action bar was pressed in the
        // input update that the last key change ran.
        private (bool Ability, bool Action) Pressed(int slotIndex)
        {
            return (input.AbilitySlotPressedThisFrame(slotIndex), input.ActionSlotPressedThisFrame(slotIndex));
        }
    }
}
