using System;
using System.Collections.Generic;
using Mmorpg.Client.Core;
using Mmorpg.WorldData.Abilities;
using Mmorpg.WorldData.Text;
using UnityEngine;

namespace Mmorpg.Client.Combat
{
    // The compiled ability catalog that the client resolved at start, the same one SimulationWorker
    // runs with. It gives the definitions by id, in ordinal id order, the global cooldown, and the
    // consumables by item id; the names and descriptions are in the ability text table.
    public sealed class ClientAbilityCatalog
    {
        private readonly Dictionary<string, AbilityDefinition> definitions;
        private readonly AbilityDefinition[] ordered;
        private readonly Dictionary<string, ConsumableDefinition> consumables;

        private ClientAbilityCatalog(AbilityCatalogRuntimeDocument runtime, TextCatalog texts)
        {
            Runtime = runtime;
            Texts = texts;
            ordered = (AbilityDefinition[])runtime.Abilities.Clone();
            Array.Sort(ordered, (left, right) => string.CompareOrdinal(left.Id, right.Id));
            definitions = new Dictionary<string, AbilityDefinition>(ordered.Length, StringComparer.Ordinal);
            for (var index = 0; index < ordered.Length; index++)
            {
                definitions.Add(ordered[index].Id, ordered[index]);
            }

            var runtimeConsumables = runtime.Consumables ?? Array.Empty<ConsumableDefinition>();
            consumables = new Dictionary<string, ConsumableDefinition>(runtimeConsumables.Length, StringComparer.Ordinal);
            for (var index = 0; index < runtimeConsumables.Length; index++)
            {
                consumables.Add(runtimeConsumables[index].ItemId, runtimeConsumables[index]);
            }
        }

        public AbilityCatalogRuntimeDocument Runtime { get; }

        public TextCatalog Texts { get; }

        public string Revision
        {
            get { return Runtime.Revision; }
        }

        public float GlobalCooldownSeconds
        {
            get { return Runtime.GlobalCooldownSeconds; }
        }

        // Every definition in ordinal id order.
        public IReadOnlyList<AbilityDefinition> Definitions
        {
            get { return ordered; }
        }

        public static bool TryLoad(
            string json,
            TextCatalog texts,
            out ClientAbilityCatalog catalog,
            out string error)
        {
            catalog = null;
            if (texts == null)
            {
                error = "The ability catalog needs the text catalog.";
                return false;
            }

            if (!TryParse(json, out var runtime, out error))
            {
                return false;
            }

            catalog = new ClientAbilityCatalog(runtime, texts);
            return true;
        }

        // A catalog from a checked runtime document, such as a test catalog.
        public static ClientAbilityCatalog Create(AbilityCatalogRuntimeDocument runtime, TextCatalog texts)
        {
            if (runtime == null)
            {
                throw new ArgumentNullException(nameof(runtime));
            }

            AbilityCatalogCompiler.ValidateRuntime(runtime);
            return new ClientAbilityCatalog(runtime, texts ?? TextCatalog.Empty(TextTableFormat.SourceLocale));
        }

        // Parses the compiled JSON and accepts it only when it is exactly what the compiler wrote,
        // its revision included.
        public static bool TryParse(string json, out AbilityCatalogRuntimeDocument runtime, out string error)
        {
            runtime = null;
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(json))
            {
                error = "The ability catalog is missing.";
                return false;
            }

            try
            {
                var document = JsonUtility.FromJson<AbilityCatalogJsonDocument>(json);
                if (document == null)
                {
                    error = "The ability catalog is empty.";
                    return false;
                }

                if (document.formatVersion != AbilityCatalogFormat.Version)
                {
                    error = "The ability catalog has format version " + document.formatVersion
                        + "; this client reads version " + AbilityCatalogFormat.Version + ".";
                    return false;
                }

                var parsed = document.ToRuntime();
                AbilityCatalogCompiler.ValidateRuntime(parsed);
                runtime = parsed;
                return true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }
        }

        // The ability catalog of the content set that the client resolves at start.
        public static ClientContentRequest ContentRequest(string bundledJson)
        {
            return new ClientContentRequest(
                ClientContentKinds.AbilityCatalog,
                ClientContentKinds.CoreCatalogId,
                null,
                AbilityCatalogFormat.Version,
                bundledJson,
                TryValidateContent);
        }

        public static bool TryValidateContent(string json, out ClientContentHeader header, out string error)
        {
            header = null;
            if (!TryParse(json, out var runtime, out error))
            {
                return false;
            }

            header = new ClientContentHeader(runtime.CatalogId, null, runtime.FormatVersion, runtime.Revision);
            return true;
        }

        public bool TryGetDefinition(string abilityId, out AbilityDefinition definition)
        {
            return definitions.TryGetValue(abilityId ?? string.Empty, out definition);
        }

        // The consumable of an item definition, such as a potion, or false for an item that cannot
        // be used.
        public bool TryGetConsumable(string itemId, out ConsumableDefinition consumable)
        {
            return consumables.TryGetValue(itemId ?? string.Empty, out consumable);
        }

        // The ability's name from the text table, or its id when the catalog does not know it.
        public string GetDisplayName(string abilityId)
        {
            return TryGetDefinition(abilityId, out _)
                ? Texts.Get(TextKeys.AbilityName(abilityId))
                : abilityId ?? string.Empty;
        }

        public string GetDescription(string abilityId)
        {
            return TryGetDefinition(abilityId, out _)
                ? Texts.Get(TextKeys.AbilityDescription(abilityId))
                : string.Empty;
        }
    }
}
