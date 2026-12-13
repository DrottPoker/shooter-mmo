using System;
using System.Globalization;
using Mmorpg.Client.Items;
using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Items;
using TMPro;
using UnityEngine;

namespace Mmorpg.Client.Ui
{
    // The Gold tab of the Admin menu: the character's balance as the inventory holds it, and gold
    // to grant. A Development worker credits it through GameService, which writes an admin_grant
    // ledger row; the changed balance arrives in the item state before the answer, so the readout
    // follows the inventory and the tab shows only the answer to its own last intent.
    public sealed class TemporaryAdminCurrencyTab : IDisposable
    {
        // The most gold one grant may carry, as the protocol bounds it.
        public const long MaximumGrantedCurrency = 1000000000;

        private readonly InventoryClientState inventory;
        private readonly TextMeshProUGUI readout;
        private readonly TMP_InputField amountField;
        private readonly TemporaryAdminIntentResultLine result;

        public TemporaryAdminCurrencyTab(
            RectTransform page,
            InventoryClientState inventory,
            Func<RealtimeAdminIntent, string, bool> send)
        {
            if (page == null)
            {
                throw new ArgumentNullException(nameof(page));
            }

            this.inventory = inventory;

            TemporaryMenuWindow.AddSection(page, "Gold");
            readout = TemporaryMenuWindow.AddValue(page, "Now");

            TemporaryMenuWindow.AddSection(page, "Grant");
            var grantRow = TemporaryMenuWindow.AddButtonRow(page);
            amountField = TemporaryUiKit.CreateIntegerField(grantRow, string.Empty, 120f);
            TemporaryUiKit.CreateButton(grantRow, "Grant gold", () => RequestGrant(amountField.text), true, TemporaryButtonTone.Normal);
            TemporaryMenuWindow.AddNote(
                page,
                "Adds to your balance, up to " + Number(VendorPricing.MaximumCurrencyBalance) + " in all.");

            result = new TemporaryAdminIntentResultLine(page, send);

            if (inventory != null)
            {
                inventory.Changed += Refresh;
            }

            Refresh();
        }

        public string ReadoutText
        {
            get { return readout.text; }
        }

        // The answer to the tab's last intent, or why it was not sent; empty before one.
        public string ResultText
        {
            get { return result.Text; }
        }

        public void Dispose()
        {
            if (inventory != null)
            {
                inventory.Changed -= Refresh;
            }
        }

        // Such as "12,500 gold".
        public static string ReadoutFor(CharacterInventorySnapshot snapshot)
        {
            return snapshot == null ? "Shows once your inventory loaded." : Number(snapshot.Currency) + " gold";
        }

        // A whole amount of gold from 1 to the protocol's largest grant.
        public static bool TryParseAmount(string text, out long amount, out string error)
        {
            amount = 0;
            error = "Enter an amount of gold from 1 to " + Number(MaximumGrantedCurrency) + ".";
            if (!long.TryParse((text ?? string.Empty).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                || value < 1
                || value > MaximumGrantedCurrency)
            {
                return false;
            }

            amount = value;
            error = string.Empty;
            return true;
        }

        public bool RequestGrant(string text)
        {
            if (!TryParseAmount(text, out var amount, out var error))
            {
                result.ShowInvalid(error);
                return false;
            }

            return result.Send(RealtimeAdminIntent.CreateGrantCurrency(Guid.NewGuid(), amount), "Grant " + Number(amount) + " gold");
        }

        // The menu hands on every answer; the tab shows those to its own intents.
        public void OnIntentCompleted(RealtimeAdminIntentResult answer)
        {
            result.OnIntentCompleted(answer);
        }

        // The tools are off or the session ended: no answer comes for what was sent.
        public void ForgetPending()
        {
            result.ForgetPending();
        }

        private void Refresh()
        {
            readout.text = ReadoutFor(inventory != null ? inventory.FullSnapshot : null);
        }

        private static string Number(long value)
        {
            return value.ToString("N0", CultureInfo.InvariantCulture);
        }
    }
}
