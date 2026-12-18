using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;

namespace Mmorpg.Client.Editor
{
    // ArtAppearanceCatalogs owns the on-demand entries. Recalculate sharing after changing them.
    public static class ArtBodyContentEntries
    {
        public static int Apply(IReadOnlyDictionary<string, string> entries)
        {
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings == null)
            {
                throw new InvalidOperationException("The project has no Addressables settings.");
            }

            var contentGroup = ClientAddressablesLayout.EnsureGroup(settings, ClientAddressablesLayout.BodyContentGroup);
            var changes = ClientAddressablesLayout.SetEntries(settings, contentGroup, entries.ToDictionary(
                pair => AssetDatabase.AssetPathToGUID(pair.Value),
                pair => pair.Key));
            changes += ClientBundleDependencies.Apply(settings);
            if (changes > 0)
            {
                settings.SetDirty(AddressableAssetSettings.ModificationEvent.BatchModification, null, true, true);
                AssetDatabase.SaveAssets();
            }

            return changes;
        }

        public static List<string> Problems(IReadOnlyDictionary<string, string> entries)
        {
            var problems = new List<string>();
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            var contentGroup = settings != null ? settings.FindGroup(ClientAddressablesLayout.BodyContentGroup) : null;
            if (contentGroup == null)
            {
                problems.Add("Missing group " + ClientAddressablesLayout.BodyContentGroup + ".");
                return problems;
            }

            var actual = contentGroup.entries.ToDictionary(entry => entry.address, entry => entry.AssetPath, StringComparer.Ordinal);
            foreach (var pair in entries)
            {
                if (!actual.TryGetValue(pair.Key, out var path) || path != pair.Value)
                {
                    problems.Add(pair.Value + " must be an entry of " + contentGroup.Name + " with the address " + pair.Key + ".");
                }
            }

            problems.AddRange(actual.Keys.Where(address => !entries.ContainsKey(address))
                .Select(address => contentGroup.Name + " holds " + address + ", which no catalog names."));
            return problems;
        }
    }
}
