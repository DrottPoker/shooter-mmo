using System;
using System.Globalization;
using System.Text;
using Mmorpg.Client.Combat;
using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Text;
using TMPro;
using UnityEngine;

namespace Mmorpg.Client.Ui
{
    // The ability bar section of the Debug menu's Abilities tab, a check beside the Abilities
    // window, which the player changes the bar with: the bar as the worker sent it, a slot to change, a button per ability that puts it in
    // that slot, one that empties it, and the worker's answer to the last change with the player's
    // text for a refusal. The worker stores the bar with the character, and the bar shows a change
    // once the worker sent the stored one. A change while the last one waits for its answer is
    // refused at once with the player's busy text.
    public sealed class TemporaryDebugAbilityBarSection
    {
        private readonly AbilityClientController abilities;
        private readonly TextCatalog texts;
        private readonly Action<string, Color> setStatus;
        private readonly TextMeshProUGUI slots;
        private readonly TextMeshProUGUI slot;
        private readonly TextMeshProUGUI result;
        private int slotIndex;

        public TemporaryDebugAbilityBarSection(
            RectTransform page,
            AbilityClientController abilities,
            TextCatalog texts,
            Action<string, Color> setStatus,
            params string[] abilityIds)
        {
            if (page == null)
            {
                throw new ArgumentNullException(nameof(page));
            }

            this.abilities = abilities;
            this.texts = texts ?? TextCatalog.Empty(TextTableFormat.SourceLocale);
            this.setStatus = setStatus ?? throw new ArgumentNullException(nameof(setStatus));

            TemporaryMenuWindow.AddSection(page, "Ability bar");
            slots = TemporaryMenuWindow.AddValue(page, "Bar");
            slot = TemporaryMenuWindow.AddStepper(page, "Slot", Step);
            foreach (var abilityId in abilityIds ?? Array.Empty<string>())
            {
                var row = TemporaryMenuWindow.AddButtonRow(page);
                var id = abilityId;
                TemporaryUiKit.CreateButton(row, "Place " + id, () => Place(id), true, TemporaryButtonTone.Normal);
            }

            var clearRow = TemporaryMenuWindow.AddButtonRow(page);
            TemporaryUiKit.CreateButton(clearRow, "Clear slot", () => Place(null), true, TemporaryButtonTone.Normal);
            result = TemporaryMenuWindow.AddValue(page, "Last change");
            TemporaryMenuWindow.AddNote(
                page,
                "The worker stores the bar with the character, so it follows the character to every "
                + "Shard; the bar shows a change once the worker stored it.");
            Refresh();
        }

        // The slot that the buttons change, from 0 for slot 1 to 9 for slot 10.
        public int SlotIndex
        {
            get { return slotIndex; }
        }

        public string SlotText
        {
            get { return slot.text; }
        }

        public string SlotsText
        {
            get { return slots.text; }
        }

        public string ResultText
        {
            get { return result.text; }
        }

        // Moves the chosen slot by the step, wrapping around from slot 10 to slot 1.
        public void Step(int step)
        {
            slotIndex = ((slotIndex + step) % AbilityBar.SlotCount + AbilityBar.SlotCount) % AbilityBar.SlotCount;
            Refresh();
        }

        // Asks the worker to put the ability in the chosen slot, or to empty it for null.
        public void Place(string abilityId)
        {
            if (abilities == null)
            {
                setStatus("The ability bar needs a realtime session.", TemporaryUiKit.WarningColor);
                return;
            }

            if (!abilities.TrySetBarSlot(slotIndex, abilityId, out _, out var error))
            {
                // A change that waits for its answer refuses the next with the player's busy text.
                setStatus(
                    abilities.IsBarChangePending
                        ? HudMessageLine.TextFor(texts, RealtimeAbilityBarErrorCodes.Busy, error, null)
                        : error,
                    TemporaryUiKit.WarningColor);
                return;
            }

            var slotNumber = (slotIndex + 1).ToString(CultureInfo.InvariantCulture);
            setStatus(
                abilityId != null ? "Placing " + abilityId + " in slot " + slotNumber + "." : "Clearing slot " + slotNumber + ".",
                TemporaryUiKit.TextSecondary);
        }

        public void Refresh()
        {
            slot.text = (slotIndex + 1).ToString(CultureInfo.InvariantCulture) + " (key " + AbilityBar.KeyLabel(slotIndex) + ")";
            if (abilities == null)
            {
                Set(slots, "-", TemporaryUiKit.TextMuted);
                Set(result, "-", TemporaryUiKit.TextMuted);
                return;
            }

            if (abilities.HasBar)
            {
                Set(slots, BarText(abilities.Bar), TemporaryUiKit.TextPrimary);
            }
            else
            {
                Set(slots, "not received", TemporaryUiKit.TextMuted);
            }

            var answer = abilities.LastBarResult;
            if (answer == null)
            {
                Set(result, "none yet", TemporaryUiKit.TextMuted);
            }
            else if (answer.Succeeded)
            {
                Set(result, "stored", TemporaryUiKit.SuccessColor);
            }
            else
            {
                Set(
                    result,
                    answer.Error.Code + ": " + HudMessageLine.TextFor(texts, answer.Error.Code, answer.Error.Message, null),
                    TemporaryUiKit.WarningColor);
            }
        }

        // One line per filled slot, as "number: ability id", or "empty".
        public static string BarText(AbilityBar bar)
        {
            var text = new StringBuilder();
            for (var index = 0; index < bar.Count; index++)
            {
                if (bar[index] != null)
                {
                    text.Append(text.Length > 0 ? "\n" : string.Empty)
                        .Append((index + 1).ToString(CultureInfo.InvariantCulture))
                        .Append(": ")
                        .Append(bar[index]);
                }
            }

            return text.Length > 0 ? text.ToString() : "empty";
        }

        private static void Set(TextMeshProUGUI text, string value, Color color)
        {
            text.text = value;
            text.color = color;
        }
    }
}
