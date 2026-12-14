using System.Linq;
using Mmorpg.Client.Gameplay;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Mmorpg.Client.Tests.EditMode
{
    // The digits use the ability bar and Shift with them the action bar. The checked-in actions
    // bind each action slot to Shift held before the slot's digit, on the keys of a keyboard of
    // the test's own, and a digit pressed while Shift is held on that keyboard does not count for
    // the ability bar. Input actions run only in the player's updates, so an Edit Mode test reads
    // the bindings and the keyboard's state rather than a press of an action;
    // ActionSlotKeyPlayModeTests presses the keys through the actions in Play Mode. The keyboard is
    // removed after each test, so the Editor's own devices stay as they were.
    public sealed class ActionSlotKeyTests
    {
        private const string InputActionsPath = "Assets/Input/PlayerControls.inputactions";
        private static readonly Key[] Digits =
        {
            Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5,
            Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9, Key.Digit0
        };

        private Keyboard keyboard;
        private InputActionAsset actions;

        [SetUp]
        public void SetUp()
        {
            keyboard = InputSystem.AddDevice<Keyboard>("ActionSlotKeyTestsKeyboard");
            actions = AssetDatabase.LoadAssetAtPath<InputActionAsset>(InputActionsPath);
            Assert.That(actions, Is.Not.Null, InputActionsPath);
        }

        [TearDown]
        public void TearDown()
        {
            InputSystem.RemoveDevice(keyboard);
        }

        // Shift+1 is action slot 1 and never ability slot 1: the action's composite needs either
        // Shift key held before the digit, and the ability slot's plain digit does not count
        // while Shift is held.
        [Test]
        public void ShiftAndADigitUseTheActionSlotAndNotTheAbilitySlot()
        {
            for (var index = 0; index < LocalPlayerInput.ActionSlotCount; index++)
            {
                var bindings = actions.FindAction(LocalPlayerInput.ActionSlotActionName(index)).bindings;
                var modifier = bindings.Single(binding => binding.name == "modifier");
                var key = bindings.Single(binding => binding.name == "binding");
                Assert.That(InputControlPath.Matches(modifier.effectivePath, keyboard.shiftKey), Is.True, index.ToString());
                Assert.That(InputControlPath.Matches(key.effectivePath, keyboard[Digits[index]]), Is.True, index.ToString());
                Assert.That(
                    Digits.Where((digit, other) => other != index).Any(digit => InputControlPath.Matches(key.effectivePath, keyboard[digit])),
                    Is.False,
                    "One digit per slot.");
            }

            foreach (var shift in new[] { Key.LeftShift, Key.RightShift })
            {
                Hold(shift, Key.Digit1);
                Assert.That(keyboard.shiftKey.isPressed, Is.True, shift.ToString());
                Assert.That(LocalPlayerInput.CountsAsAbilityPress(true, keyboard), Is.False, shift.ToString());
            }
        }

        // A plain 1 is ability slot 1 and never action slot 1: the ability slot's binding is the
        // digit alone and counts without Shift, and the action slot's composite needs Shift.
        [Test]
        public void APlainDigitUsesTheAbilitySlotAndNotTheActionSlot()
        {
            for (var index = 0; index < LocalPlayerInput.AbilitySlotCount; index++)
            {
                var binding = actions.FindAction(LocalPlayerInput.AbilitySlotActionName(index)).bindings.Single();
                Assert.That(InputControlPath.Matches(binding.effectivePath, keyboard[Digits[index]]), Is.True, index.ToString());
                Assert.That(binding.isPartOfComposite, Is.False);
            }

            Hold(Key.Digit1);
            Assert.That(keyboard.shiftKey.isPressed, Is.False);
            Assert.That(LocalPlayerInput.CountsAsAbilityPress(true, keyboard), Is.True);
            Assert.That(LocalPlayerInput.CountsAsAbilityPress(false, keyboard), Is.False, "No press, no use.");
            Assert.That(LocalPlayerInput.CountsAsAbilityPress(true, null), Is.True, "Without a keyboard nothing holds Shift.");

            var composite = actions.FindAction(LocalPlayerInput.ActionSlotActionName(0)).bindings[0];
            Assert.That(composite.isComposite, Is.True);
            Assert.That(composite.effectivePath, Does.StartWith("OneModifier"), "The digit alone never completes the action slot.");
        }

        // Puts the test's keyboard in a state with exactly these keys held.
        private void Hold(params Key[] keys)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
            InputSystem.Update();
        }
    }
}
