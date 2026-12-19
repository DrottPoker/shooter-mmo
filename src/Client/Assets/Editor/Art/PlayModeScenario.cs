using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mmorpg.Client.App;
using Mmorpg.Client.Combat;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Items;
using Mmorpg.Client.Ui;
using Mmorpg.Client.WorldActors;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Editor
{
    // Hold each checkpoint until the CLI acknowledges the Game view capture.
    internal static class PlayModeScenario
    {
        private static readonly Dictionary<string, UiCommand> Windows = new Dictionary<string, UiCommand>
        {
            ["Inventory"] = UiCommand.ToggleInventory,
            ["Equipment"] = UiCommand.ToggleEquipment,
            ["Abilities"] = UiCommand.ToggleAbilities,
            ["Quests"] = UiCommand.ToggleQuestLog,
        };

        public static string Problem(GameViewJob job)
        {
            if (job.views != null && job.views.Length != 0)
            {
                return "choose either scenarios or art views";
            }

            var seen = new HashSet<string>();
            foreach (var step in job.scenarios)
            {
                if (string.IsNullOrEmpty(step) || !seen.Add(step))
                {
                    return "empty or duplicate scenario";
                }

                switch (step)
                {
                    case "Login":
                        if (seen.Count != 1) return "Login must be first";
                        break;
                    case "Characters":
                        if (seen.Count != job.scenarios.Length) return "Characters must be last";
                        break;
                    case "World":
                    case "SwitchWorld":
                    case "Attack":
                        break;
                    case "Equip":
                        if (string.IsNullOrEmpty(job.itemId) || string.IsNullOrEmpty(job.slotId)) return "Equip needs itemId and slotId";
                        break;
                    case "Cast":
                        if (string.IsNullOrEmpty(job.abilityId)) return "Cast needs abilityId";
                        break;
                    default:
                        if (!Windows.ContainsKey(step)) return "unknown scenario " + step;
                        break;
                }
            }

            return null;
        }

        public static IEnumerator Run(GameViewJob job, ClientBootstrap bootstrap, GameViewStatus status, Action<string> phase)
        {
            void Count(string message, string trace, LogType type)
            {
                if (type == LogType.Warning) status.warnings++;
                else if (type == LogType.Error || type == LogType.Assert || type == LogType.Exception) status.errors++;
            }

            Application.logMessageReceived += Count;
            try
            {
                var joined = false;
                foreach (var step in job.scenarios)
                {
                    if (step != "Login" && !joined)
                    {
                        yield return GameViewLogin.Enter(bootstrap, job.shard, phase, value => status.account = value, _ => { }, true);
                        joined = true;
                    }

                    phase("prepare " + step);
                    if (step == "Login")
                    {
                        yield return Until(() => Object.FindAnyObjectByType<LoginMenuPanel>() != null, step);
                    }
                    else if (step == "Characters" || step == "SwitchWorld")
                    {
                        var failed = false;
                        yield return bootstrap.WorldExit.Leave(_ => failed = true, null);
                        if (failed) throw new InvalidOperationException("The worker refused leave.");
                        yield return Until(SelectionReady, "character selection");
                        if (step == "SwitchWorld")
                        {
                            var panel = Find<CharacterSelectPanel>();
                            panel.State.SelectShard("local-shard-2");
                            if (panel.State.SelectedShard?.id != "local-shard-2" || !panel.State.CanEnterWorld)
                            {
                                throw new InvalidOperationException("Start the second local shard and check character availability.");
                            }

                            // Another shard cannot take the character until the old worker releases it.
                            yield return null;
                            yield return Until(() => string.IsNullOrEmpty(panel.BodyNoteText), "release from the first World", 90f);
                            yield return new WaitForSecondsRealtime(1f);
                            panel.BeginJoin();
                            yield return Until(() => bootstrap.Session.SelectedShard?.id == "local-shard-2"
                                && Object.FindAnyObjectByType<WorldSceneContext>()?.IsWorldShown == true, step, 90f);
                        }
                    }
                    else if (Windows.TryGetValue(step, out var command))
                    {
                        if (Open(step)) throw new InvalidOperationException(step + " was already open.");
                        Find<UiWindowManager>().Press(command);
                        yield return Until(() => Open(step), step);
                    }
                    else if (step == "Equip")
                    {
                        yield return Equip(job);
                        Find<InventoryWindows>().SetEquipmentOpen(true);
                        yield return Until(() => Open("Equipment"), step);
                    }
                    else if (step == "Cast")
                    {
                        var abilities = Find<AbilityClientController>();
                        if (!abilities.TryUseAbility(job.abilityId, out var id, out var error)) throw new InvalidOperationException(error);
                        yield return Until(() => abilities.LastResult?.OperationId == id, step);
                        if (!abilities.LastResult.Succeeded) throw new InvalidOperationException("The worker refused the ability.");
                    }
                    else if (step == "Attack")
                    {
                        var player = Find<WorldSceneContext>().LocalPlayer;
                        var mob = Object.FindObjectsByType<MobView>()
                            .Where(value => value.IsTargetActive && !value.IsConcealed)
                            .OrderBy(value => (value.TargetPosition - player.transform.position).sqrMagnitude)
                            .ThenBy(value => value.TargetEntityId).FirstOrDefault();
                        if (!mob) throw new InvalidOperationException("No visible Mob near the test character.");
                        var combat = Find<CombatClientController>();
                        if (!combat.TryAttackTarget(mob.TargetEntityId, out var id, out var error)) throw new InvalidOperationException(error);
                        yield return Until(() => combat.State.LastIntentResult?.OperationId == id, step);
                        if (!combat.State.LastIntentResult.Succeeded) throw new InvalidOperationException("The worker refused the attack.");
                    }

                    yield return new WaitForSecondsRealtime(0.5f);
                    phase("capture " + step);
                    yield return Until(() => File.Exists(job.status + "." + step), "capture " + step, 120f);
                    status.done++;
                    if (step == "Equip") Find<InventoryWindows>().SetEquipmentOpen(false);
                    if (Windows.TryGetValue(step, out var close))
                    {
                        Find<UiWindowManager>().Press(close);
                        yield return Until(() => !Open(step), "close " + step);
                    }
                }

                if (status.errors > 0) throw new InvalidOperationException("Console errors during the scenario.");
            }
            finally
            {
                Application.logMessageReceived -= Count;
            }
        }

        private static IEnumerator Equip(GameViewJob job)
        {
            var inventory = Find<InventoryClientController>();
            inventory.EnsureFullState();
            yield return Until(() => inventory.State.HasCoherentFullSnapshot, "inventory");
            var snapshot = inventory.State.ConfirmedSnapshot;
            if (snapshot.Equipment.Any(slot => slot.SlotId == job.slotId && slot.Item?.DefinitionId == job.itemId))
            {
                yield break;
            }

            var item = snapshot.PermanentInventory.Slots.FirstOrDefault(slot => slot.Item?.DefinitionId == job.itemId)?.Item;
            if (item == null) throw new InvalidOperationException("Test item missing from permanent inventory.");
            if (!inventory.TryEquip(item, job.slotId, out var error)) throw new InvalidOperationException(error);
            yield return Until(() => !inventory.State.HasPendingOperations && inventory.State.HasCoherentFullSnapshot
                && inventory.State.ConfirmedSnapshot.Equipment.Any(slot => slot.SlotId == job.slotId && slot.Item?.ItemInstanceId == item.ItemInstanceId),
                "confirmed equipment");
        }

        private static bool SelectionReady()
        {
            var panel = Object.FindAnyObjectByType<CharacterSelectPanel>();
            return panel != null && !panel.IsBusy && panel.State.CharactersLoaded && panel.State.SelectedCharacter != null;
        }

        private static bool Open(string step)
        {
            switch (step)
            {
                case "Inventory": return Find<InventoryWindows>().IsInventoryOpen;
                case "Equipment": return Find<InventoryWindows>().IsEquipmentOpen;
                case "Abilities": return Find<AbilitiesWindow>().IsOpen;
                case "Quests": return Find<QuestWindows>().IsLogOpen;
                default: throw new ArgumentException(step);
            }
        }

        private static T Find<T>() where T : Component
        {
            var component = Object.FindAnyObjectByType<T>();
            if (!component) throw new InvalidOperationException("Missing " + typeof(T).Name);
            return component;
        }

        private static IEnumerator Until(Func<bool> ready, string step, float seconds = 20f)
        {
            var deadline = Time.realtimeSinceStartup + seconds;
            while (!ready())
            {
                if (Time.realtimeSinceStartup > deadline) throw new TimeoutException(step);
                yield return null;
            }
        }
    }
}
