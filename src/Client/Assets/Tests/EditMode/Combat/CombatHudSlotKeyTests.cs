using System.Linq;
using NUnit.Framework;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using static Mmorpg.Client.Tests.EditMode.JoinedCombatWorld;

namespace Mmorpg.Client.Tests.EditMode
{
    // The keys of both bars as the HUD reads them in a joined World, through the checked-in
    // actions on the character's PlayerInput: 1 to 9 and 0 use the ability bar's slots and Shift
    // with them the action bar's, and both rest while the interface holds the keyboard, such as
    // while the player types, and while the character is dead. The Input System's own fixture runs
    // the test on an input system of its own, whose updates run the actions as the player's do,
    // with a keyboard of the test's own, and restores the Editor's devices and settings after it.
    public sealed class CombatHudSlotKeyTests : InputTestFixture
    {
        private const string InputActionsPath = "Assets/Input/PlayerControls.inputactions";

        private NativeLeakDetectionMode leakDetection;
        private Keyboard keyboard;
        private InputActionAsset actions;
        private JoinedCombatWorld world;

        public override void Setup()
        {
            // The fixture turns on the full leak detection and leaves it on.
            leakDetection = NativeLeakDetection.Mode;
            base.Setup();
            keyboard = InputSystem.AddDevice<Keyboard>();
            var asset = AssetDatabase.LoadAssetAtPath<InputActionAsset>(InputActionsPath);
            Assert.That(asset, Is.Not.Null, InputActionsPath);

            // A copy, so the test never enables the checked-in asset's actions. Edit Mode runs no
            // OnEnable of the PlayerInput, so the test enables them itself.
            actions = Object.Instantiate(asset);
            world = new JoinedCombatWorld(actions);
            Assert.That(world.Player.PlayerInput.Initialize(), Is.True);
            actions.Enable();
        }

        public override void TearDown()
        {
            world?.Dispose();
            if (actions != null)
            {
                actions.Disable();
                Object.DestroyImmediate(actions);
            }

            base.TearDown();
            NativeLeakDetection.Mode = leakDetection;
        }

        [Test]
        public void TheSlotKeysRestWhileTheInterfaceHoldsTheKeyboardAndWhileDead()
        {
            var held = false;
            world.Focus.AddKeyboardCapture(() => held);

            // 3 uses Mend on the character itself, and Shift+1 the potion of the action bar.
            Strike(keyboard.digit3Key);
            StrikeWithShift(keyboard.digit1Key);
            Assert.That(world.SentAbilityIntents().Select(intent => intent.AbilityId), Is.EqualTo(new[] { Mend }));
            Assert.That(world.SentItemIntents().Select(intent => intent.DefinitionId), Is.EqualTo(new[] { Healing }));
            world.Harness.Clear();

            held = true;
            Strike(keyboard.digit3Key);
            StrikeWithShift(keyboard.digit1Key);
            Assert.That(world.SentAbilityIntents(), Is.Empty, "The interface holds the keyboard.");
            Assert.That(world.SentItemIntents(), Is.Empty, "The interface holds the keyboard.");

            held = false;
            world.ApplyOwner(Mmorpg.GameProtocol.RealtimeCombatLifeState.Dead);
            world.UpdateHud();
            Strike(keyboard.digit3Key);
            StrikeWithShift(keyboard.digit1Key);
            Assert.That(world.SentAbilityIntents(), Is.Empty, "The character is dead.");
            Assert.That(world.SentItemIntents(), Is.Empty, "The character is dead.");
            Assert.That(world.Hud.MessageText, Is.Empty);

            world.ApplyOwner(Mmorpg.GameProtocol.RealtimeCombatLifeState.Alive);
            world.UpdateHud();
            Strike(keyboard.digit3Key);
            Assert.That(world.SentAbilityIntents().Select(intent => intent.AbilityId), Is.EqualTo(new[] { Mend }), "Alive again.");
        }

        // A press and a release of the key, each in an input update of its own, with the HUD's
        // frame after each.
        private void Strike(KeyControl key)
        {
            Press(key);
            world.ReadSlotKeys();
            Release(key);
            world.ReadSlotKeys();
        }

        private void StrikeWithShift(KeyControl key)
        {
            Press(keyboard.leftShiftKey);
            world.ReadSlotKeys();
            Press(key);
            world.ReadSlotKeys();
            Release(key);
            Release(keyboard.leftShiftKey);
            world.ReadSlotKeys();
        }
    }
}
