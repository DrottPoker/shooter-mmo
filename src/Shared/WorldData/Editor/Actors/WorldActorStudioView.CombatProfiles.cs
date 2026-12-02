using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Mmorpg.WorldData.Actors;
using Mmorpg.WorldData.Combat;
using Mmorpg.WorldData.Editor.ContentTools;
using Mmorpg.WorldData.Items;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace Mmorpg.WorldData.Editor.Actors
{
    // The Combat Profiles mode of Actor Studio: the catalog's combat profiles with their attack,
    // their stat multiplier, and either their values or a Mob Power divided by weight handles,
    // with the final values and the Mob Power shown live. Profiles share the actors' undo
    // history, live validation, and save. Mob Power is shown here only, never in the game.
    public sealed partial class WorldActorStudioView
    {
        private const float PartLabelWidth = 110f;
        private const float PartNumberWidth = 64f;
        private const float PartShareWidth = 64f;
        private const float PartValueWidth = 90f;

        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        // "power.weights[1]" and what follows it, in a finding of the compiler.
        private static readonly Regex WeightPath = new Regex(
            @"^power\.weights\[(?<index>[0-9]+)\]",
            RegexOptions.CultureInvariant);

        private static readonly (string Value, string Label)[] AttackStyles =
        {
            (CombatStyleIds.Melee, "Melee"),
            (CombatStyleIds.Ranged, "Ranged"),
            (CombatStyleIds.Magic, "Magic")
        };

        private static readonly (string Value, string Label)[] DamageTypes =
        {
            (DamageTypeIds.Normal, "Normal"),
            (DamageTypeIds.Fire, "Fire"),
            (DamageTypeIds.Cold, "Cold"),
            (DamageTypeIds.Nature, "Nature"),
            (DamageTypeIds.Shadow, "Shadow")
        };

        private static readonly List<string> WrittenWithChoices = new List<string> { "Values", "Power" };

        private ContentListPane<WorldActorEditorCombatProfile> combatProfileList;
        private VisualElement combatProfileActions;
        private Button removeCombatProfileButton;
        private ToolbarToggle actorsMode;
        private ToolbarToggle combatProfilesMode;
        private ContentForm<WorldActorEditorCombatProfile> combatProfileForm;
        private bool showCombatProfiles;
        private string combatProfileDetailShape = string.Empty;
        private WorldActorCombatProfileDefinition shownCompiledProfile;
        private VisualElement combatProfileResult;
        private Label mobPowerLabel;

        public bool IsShowingCombatProfiles => showCombatProfiles;

        public ContentListPane<WorldActorEditorCombatProfile> CombatProfileList => combatProfileList;

        public ContentForm<WorldActorEditorCombatProfile> CombatProfileForm => combatProfileForm;

        // The Mob Power that the Result section shows, such as "175.7", or "-" while the profile
        // has a problem.
        public string CombatProfileMobPowerText => mobPowerLabel?.text ?? string.Empty;

        // Every line of the Result section, such as "Health 240", one per line.
        public string CombatProfileResultText => combatProfileResult == null
            ? string.Empty
            : string.Join("\n", combatProfileResult.Query<VisualElement>(className: ContentToolStyles.Row).ToList()
                .Select(row => string.Join(" ", row.Query<Label>().ToList().Select(label => label.text))));

        public static string CombatProfileKey(WorldActorEditorCombatProfile profile)
        {
            return WorldActorEditorIssues.Key(WorldActorEditorIssues.CombatProfiles, profile.id);
        }

        public void ShowCombatProfiles(bool value)
        {
            showCombatProfiles = value;
            actorsMode.SetValueWithoutNotify(!value);
            combatProfilesMode.SetValueWithoutNotify(value);
            list.style.display = value ? DisplayStyle.None : DisplayStyle.Flex;
            actorActions.style.display = value ? DisplayStyle.None : DisplayStyle.Flex;
            combatProfileList.style.display = value ? DisplayStyle.Flex : DisplayStyle.None;
            combatProfileActions.style.display = value ? DisplayStyle.Flex : DisplayStyle.None;
            detailShape = string.Empty;
            combatProfileDetailShape = string.Empty;
            if (value)
            {
                OnCombatProfileSelectionChanged();
            }
            else
            {
                OnSelectionChanged();
            }
        }

        // Adds a copy of the selected profile, or a profile written with values that passes
        // validation, with a new id.
        public void CreateCombatProfile()
        {
            if (workspace == null)
            {
                return;
            }

            var source = combatProfileList.Selection.FirstOrDefault();
            var profile = source == null ? CreateDefaultCombatProfile() : WorldActorEditorJson.Clone(source);
            profile.id = CreateUnique(
                source == null ? "mob.new_profile" : source.id + ".copy",
                CombatProfiles().Select(entry => entry?.id));
            session.Change("New combat profile", () =>
                workspace.Catalog.combatProfiles = CombatProfiles().Concat(new[] { profile }).ToArray());
            combatProfileList.Select(new[] { CombatProfileKey(profile) });
            toolLayout.SetStatus(
                (source == null ? "Created a combat profile." : "Copied the combat profile '" + source.id + "'.")
                    + " A Mob's Combat Profile choice names it.",
                HelpBoxMessageType.Info);
        }

        // Removes the selected profiles that no actor uses, and names the ones that actors use.
        public void RemoveSelectedCombatProfiles()
        {
            var selection = combatProfileList.Selection;
            if (workspace == null || selection.Count == 0)
            {
                return;
            }

            var blocked = selection
                .Select(profile => (Profile: profile, Users: UsersOf(profile.id)))
                .Where(entry => entry.Users.Length > 0)
                .ToArray();
            var removable = selection.Except(blocked.Select(entry => entry.Profile)).ToArray();
            var blockedText = string.Join("; ", blocked.Select(entry =>
                entry.Profile.id + " is used by " + string.Join(", ", entry.Users.Select(ActorName))));
            if (removable.Length == 0)
            {
                toolLayout.SetStatus(
                    "Nothing was removed. Choose another combat profile for these actors first: " + blockedText + ".",
                    HelpBoxMessageType.Warning);
                return;
            }

            session.Change(
                removable.Length == 1 ? "Remove combat profile" : "Remove " + removable.Length + " combat profiles",
                () => workspace.Catalog.combatProfiles = CombatProfiles().Where(profile => !removable.Contains(profile)).ToArray());
            toolLayout.SetStatus(
                "Removed " + removable.Length + (removable.Length == 1 ? " combat profile." : " combat profiles.")
                    + (blocked.Length > 0 ? " Kept because actors use them: " + blockedText + "." : string.Empty),
                blocked.Length > 0 ? HelpBoxMessageType.Warning : HelpBoxMessageType.Info);
        }

        // Renames a profile and every actor that uses it, as one undo step. Every actor is in
        // the workspace, because all Worlds share the one catalog.
        public bool RenameCombatProfile(string currentId, string newId)
        {
            var profile = CombatProfiles().FirstOrDefault(entry => string.Equals(entry?.id, currentId, StringComparison.Ordinal));
            newId = newId?.Trim() ?? string.Empty;
            if (profile == null || newId.Length == 0 || string.Equals(currentId, newId, StringComparison.Ordinal))
            {
                combatProfileForm?.Refresh();
                return false;
            }

            if (CombatProfiles().Any(entry => !ReferenceEquals(entry, profile) && string.Equals(entry?.id, newId, StringComparison.Ordinal)))
            {
                toolLayout.SetStatus("Another combat profile already uses the id '" + newId + "'.", HelpBoxMessageType.Error);
                combatProfileForm?.Refresh();
                return false;
            }

            var users = UsersOf(currentId);
            session.Change("Combat profile id changed", () =>
            {
                profile.id = newId;
                foreach (var actor in users)
                {
                    actor.combatProfileId = newId;
                }
            });
            combatProfileList.Select(new[] { CombatProfileKey(profile) });
            toolLayout.SetStatus(
                users.Length == 0
                    ? "Renamed the combat profile."
                    : "Renamed the combat profile and updated " + users.Length + (users.Length == 1 ? " actor" : " actors") + " that use it.",
                HelpBoxMessageType.Info);
            return true;
        }

        // Switches the selected profile between values and a Power, as one undo step. From values,
        // the Power is the Mob Power of the values before the multiplier and the weights follow
        // each part's value, so the values come back as close as whole numbers allow, and a Mob of
        // Power 0 stays written with values; from a Power, the values are the ones the Power gives.
        public bool SetCombatProfileWrittenFromPower(bool fromPower)
        {
            var profile = SelectedCombatProfile;
            if (profile == null)
            {
                return false;
            }

            if (profile.IsWrittenFromPower == fromPower)
            {
                return true;
            }

            var error = string.Empty;
            var converted = false;
            session.Change(
                fromPower ? "Combat profile written from a Power" : "Combat profile written with values",
                () => converted = fromPower
                    ? WorldActorCombatProfileEditing.TryWriteFromPower(profile, workspace.ItemCatalog, out error)
                    : WorldActorCombatProfileEditing.TryWriteWithValues(profile, workspace.ItemCatalog, out error));
            if (!converted)
            {
                toolLayout.SetStatus(
                    "The profile stays written with " + (fromPower ? "values" : "a Power") + ". " + error,
                    HelpBoxMessageType.Error);
                combatProfileForm.Refresh();
                return false;
            }

            toolLayout.SetStatus(
                fromPower
                    ? "The profile is written from Power " + profile.power.value + " now, with weights that give its values."
                    : "The profile is written with the values its Power gave.",
                HelpBoxMessageType.Info);
            return true;
        }

        // Sets a part's weight of the selected profile written from a Power. With continueStep
        // the change joins the current undo step, so one drag of a handle undoes at once.
        public void SetPowerWeight(string part, int weight, bool continueStep = false)
        {
            var profile = SelectedCombatProfile;
            if (profile == null || !profile.IsWrittenFromPower)
            {
                return;
            }

            Action edit = () => WorldActorCombatProfileEditing.SetWeight(profile, part, weight);
            var label = PartName(part) + " weight changed";
            if (continueStep)
            {
                session.ChangeContinuously(label, edit);
            }
            else
            {
                session.Change(label, edit);
            }
        }

        // Adds the first Mob stat that the selected profile written with values does not have.
        public void AddCombatProfileStat()
        {
            var profile = SelectedCombatProfile;
            if (profile == null || profile.IsWrittenFromPower)
            {
                return;
            }

            var stats = profile.stats ?? Array.Empty<WorldActorEditorStatValue>();
            var statId = GearStatIds.MobStats.FirstOrDefault(id =>
                !stats.Any(stat => string.Equals(stat?.statId, id, StringComparison.Ordinal)));
            if (statId == null)
            {
                return;
            }

            session.Change("Stat added", () => profile.stats = stats
                .Concat(new[] { new WorldActorEditorStatValue { statId = statId, value = 1 } })
                .ToArray());
        }

        public void RemoveCombatProfileStat(int position)
        {
            var profile = SelectedCombatProfile;
            if (profile?.stats == null || position < 0 || position >= profile.stats.Length)
            {
                return;
            }

            session.Change("Stat removed", () =>
                profile.stats = profile.stats.Where((_, index) => index != position).ToArray());
        }

        private WorldActorEditorCombatProfile SelectedCombatProfile =>
            combatProfileForm != null && combatProfileForm.Targets.Count == 1 ? combatProfileForm.Targets[0] : null;

        private void CreateCombatProfileMode()
        {
            actorsMode = new ToolbarToggle { text = "Actors", value = true, tooltip = "Edit NPCs, Mobs, and resource nodes." };
            combatProfilesMode = new ToolbarToggle
            {
                text = "Combat Profiles",
                tooltip = "Edit the combat profiles that Mobs name: their attack, stat multiplier, and values or Mob Power."
            };
            actorsMode.RegisterValueChangedCallback(change => ShowCombatProfiles(!change.newValue));
            combatProfilesMode.RegisterValueChangedCallback(change => ShowCombatProfiles(change.newValue));
            toolLayout.Toolbar.Insert(0, combatProfilesMode);
            toolLayout.Toolbar.Insert(0, actorsMode);

            combatProfileList = new ContentListPane<WorldActorEditorCombatProfile>(
                "Combat Profiles",
                CombatProfileKey,
                profile => profile.id,
                profile => (profile.IsWrittenFromPower ? "power " + profile.power.value : "values")
                    + " | Mob Power " + CombatProfilePowerText(profile),
                profile => string.Join(" ", UsersOf(profile.id).Select(actor => actor.id + " " + actor.displayName)));
            combatProfileList.AddToggleFilter("Problems", profile => CombatProfileIssueState(profile) != null);
            combatProfileList.SelectionChanged += OnCombatProfileSelectionChanged;
            combatProfileList.style.display = DisplayStyle.None;
            toolLayout.ListSlot.Add(combatProfileList);
            combatProfileActions = new VisualElement();
            combatProfileActions.AddToClassList(ContentToolStyles.Row);
            combatProfileActions.Add(new Button(CreateCombatProfile)
            {
                text = "New",
                tooltip = "Copy the selected combat profile, or create one written with values, with a new id."
            });
            removeCombatProfileButton = new Button(RemoveSelectedCombatProfiles)
            {
                text = "Remove",
                tooltip = "Remove the selected combat profiles that no actor uses."
            };
            combatProfileActions.Add(removeCombatProfileButton);
            combatProfileActions.style.display = DisplayStyle.None;
            toolLayout.ListSlot.Add(combatProfileActions);
        }

        private void CreateCombatProfileForm()
        {
            combatProfileForm = new ContentForm<WorldActorEditorCombatProfile>(session, CombatProfileKey);
            combatProfileDetailShape = string.Empty;
        }

        private void SelectFirstCombatProfile()
        {
            var first = CombatProfiles().Where(profile => profile != null).OrderBy(profile => profile.id, StringComparer.Ordinal).FirstOrDefault();
            if (combatProfileList.Selection.Count == 0 && first != null)
            {
                combatProfileList.Select(new[] { CombatProfileKey(first) });
            }
        }

        private void OnCombatProfileSelectionChanged()
        {
            if (!showCombatProfiles || workspace == null || combatProfileForm == null)
            {
                return;
            }

            var selection = combatProfileList.Selection;
            var shape = CombatProfileDetailShape(selection);
            if (!string.Equals(shape, combatProfileDetailShape, StringComparison.Ordinal))
            {
                combatProfileDetailShape = shape;
                BuildCombatProfileDetail(selection);
            }
            else
            {
                combatProfileForm.SetTargets(selection);
            }

            combatProfileForm.ApplyIssues(CombatProfileIssues());
            removeCombatProfileButton.SetEnabled(selection.Count > 0);
        }

        // The detail is rebuilt only when its layout changes, so typing keeps focus and a handle
        // keeps its drag: the weight rows stay whatever the weights are.
        private static string CombatProfileDetailShape(IReadOnlyList<WorldActorEditorCombatProfile> selection)
        {
            if (selection.Count != 1)
            {
                return selection.Count == 0 ? "none" : "many";
            }

            var profile = selection[0];
            return "one:" + profile.id + ":" + (profile.IsWrittenFromPower ? "power" : "values:" + (profile.stats?.Length ?? 0));
        }

        private void BuildCombatProfileDetail(IReadOnlyList<WorldActorEditorCombatProfile> selection)
        {
            combatProfileForm.Clear();
            form?.Clear();
            detailShape = string.Empty;
            toolLayout.Detail.Clear();
            combatProfileResult = null;
            mobPowerLabel = null;
            if (selection.Count != 1)
            {
                ShowDetailHint(selection.Count == 0
                    ? "Select a combat profile, or create one with New."
                    : selection.Count + " combat profiles selected. Select one to edit it; Remove removes every selected profile that no actor uses.");
                combatProfileForm.SetTargets(selection);
                return;
            }

            // The compiled profile that every row below shows, computed once per refresh.
            combatProfileForm.Watch(() => shownCompiledProfile = WorldActorCombatProfileEditing.Compile(
                SelectedCombatProfile,
                workspace?.ItemCatalog));
            toolLayout.Detail.Add(BuildCombatProfileIdentity());
            toolLayout.Detail.Add(BuildAttackSection());
            toolLayout.Detail.Add(BuildWrittenWithSection(selection[0]));
            toolLayout.Detail.Add(BuildCombatProfileResult());
            combatProfileForm.SetTargets(selection);
        }

        private VisualElement BuildCombatProfileIdentity()
        {
            var section = ContentToolStyles.CreateSection("Combat Profile");
            var idField = new TextField("Stable Profile Id")
            {
                isDelayed = true,
                tooltip = "Renaming also updates every actor that uses the profile, in one undo step."
            };
            idField.RegisterValueChangedCallback(change => RenameCombatProfile(change.previousValue, change.newValue));
            combatProfileForm.Watch(() => idField.SetValueWithoutNotify(SelectedCombatProfile?.id ?? string.Empty));
            combatProfileForm.Register("id", idField);
            section.Add(idField);
            var usedBy = ContentToolStyles.CreateHint(string.Empty);
            combatProfileForm.Watch(() =>
            {
                var users = SelectedCombatProfile == null ? Array.Empty<WorldActorEditorDefinition>() : UsersOf(SelectedCombatProfile.id);
                usedBy.text = users.Length == 0
                    ? "Used by no actor."
                    : "Used by " + string.Join(", ", users.Select(ActorName)) + ".";
            });
            section.Add(usedBy);
            return section;
        }

        private VisualElement BuildAttackSection()
        {
            var section = ContentToolStyles.CreateSection("Attack");
            var style = combatProfileForm.Choice("Attack Style", "attackStyle", () => AttackStyles, profile => profile.attackStyle, (profile, value) => profile.attackStyle = value);
            style.tooltip = "How the Mob attacks. Its damage counts in Mob Power as the Power stat of this style would give it.";
            section.Add(style);
            var damageType = combatProfileForm.Choice("Damage Type", "attackDamageType", () => DamageTypes, profile => profile.attackDamageType, (profile, value) => profile.attackDamageType = value);
            damageType.tooltip = "The damage type of every hit. Magic Defense counts against magic attacks, Armor against the others.";
            section.Add(damageType);
            var interval = combatProfileForm.Float("Attack Interval Seconds", "attackIntervalSeconds", profile => profile.attackIntervalSeconds, (profile, value) => profile.attackIntervalSeconds = value);
            interval.tooltip = "Seconds between attacks, 0.5 to 60. A Mob written from a Power keeps its damage per second, so a longer interval gives bigger hits.";
            section.Add(interval);
            var range = combatProfileForm.Float("Attack Range", "attackRange", profile => profile.attackRange, (profile, value) => profile.attackRange = value);
            range.tooltip = "Metres from the Mob to the closest point of its target, above 0 to 64.";
            section.Add(range);
            var multiplier = combatProfileForm.Integer("Stat Multiplier %", "statMultiplierPercent", profile => profile.statMultiplierPercent, (profile, value) => profile.statMultiplierPercent = value);
            multiplier.tooltip = "Scales the health, the damage, Armor, Magic Defense, and Penetration, and with them the Mob Power, "
                + WorldActorCombatRules.MinimumStatMultiplierPercent + " to " + WorldActorCombatRules.MaximumStatMultiplierPercent
                + ". 100 leaves the values as written; an elite may have 250.";
            section.Add(multiplier);
            return section;
        }

        private VisualElement BuildWrittenWithSection(WorldActorEditorCombatProfile profile)
        {
            var section = ContentToolStyles.CreateSection("Written With");
            var writtenWith = new DropdownField("Written With", WrittenWithChoices, profile.IsWrittenFromPower ? 1 : 0)
            {
                tooltip = "Values: set the health, the damage, and the stats, and read the Mob Power. "
                    + "Power: set the Mob Power and divide it with a handle per part. Switching keeps the values as close as whole numbers allow."
            };
            writtenWith.RegisterValueChangedCallback(_ => SetCombatProfileWrittenFromPower(writtenWith.index == 1));
            combatProfileForm.Watch(() =>
                writtenWith.SetValueWithoutNotify(WrittenWithChoices[SelectedCombatProfile?.IsWrittenFromPower == true ? 1 : 0]));
            section.Add(writtenWith);
            if (profile.IsWrittenFromPower)
            {
                BuildPowerFields(section);
            }
            else
            {
                BuildValueFields(section, profile);
            }

            return section;
        }

        private void BuildValueFields(VisualElement section, WorldActorEditorCombatProfile profile)
        {
            var health = combatProfileForm.Integer("Maximum Health", "maximumHealth", entry => entry.maximumHealth, (entry, value) => entry.maximumHealth = value);
            health.tooltip = "The Mob's health before the multiplier, 1 to " + CombatContentRules.MaximumHealth + ".";
            section.Add(health);
            var minimum = combatProfileForm.Integer("Minimum Damage", "minimumDamage", entry => entry.minimumDamage, (entry, value) => entry.minimumDamage = value);
            minimum.tooltip = "The smallest hit before the multiplier, from 0 to the maximum damage.";
            section.Add(minimum);
            var maximum = combatProfileForm.Integer("Maximum Damage", "maximumDamage", entry => entry.maximumDamage, (entry, value) => entry.maximumDamage = value);
            maximum.tooltip = "The largest hit before the multiplier, 1 to " + CombatContentRules.MaximumDamage + ".";
            section.Add(maximum);

            var hint = ContentToolStyles.CreateHint(
                "Stats beyond health and damage, in whole numbers; a chance counts percent points and stays within its highest value in the stat catalog.");
            combatProfileForm.Register("stats", hint);
            section.Add(hint);
            var stats = profile.stats ?? Array.Empty<WorldActorEditorStatValue>();
            for (var position = 0; position < stats.Length; position++)
            {
                section.Add(BuildCombatStatRow(position));
            }

            var add = new Button(AddCombatProfileStat) { text = "Add Stat", tooltip = "Add a Mob stat that the profile does not have yet." };
            add.SetEnabled(GearStatIds.MobStats.Any(id => !stats.Any(stat => string.Equals(stat?.statId, id, StringComparison.Ordinal))));
            section.Add(add);
        }

        private VisualElement BuildCombatStatRow(int position)
        {
            var row = new VisualElement();
            row.AddToClassList(ContentToolStyles.Row);
            var path = "stats[" + position + "]";
            var stat = combatProfileForm.Choice(
                "Stat",
                path + ".statId",
                MobStatOptions,
                entry => CombatStatAt(entry, position)?.statId,
                (entry, value) =>
                {
                    var target = CombatStatAt(entry, position);
                    if (target != null)
                    {
                        target.statId = value;
                    }
                });
            stat.style.flexGrow = 1f;
            row.Add(stat);
            var value = combatProfileForm.Integer(
                "Value",
                path + ".value",
                entry => CombatStatAt(entry, position)?.value ?? 0,
                (entry, newValue) =>
                {
                    var target = CombatStatAt(entry, position);
                    if (target != null)
                    {
                        target.value = newValue;
                    }
                });
            value.style.flexGrow = 1f;
            row.Add(value);
            row.Add(new Button(() => RemoveCombatProfileStat(position)) { text = "Remove" });
            return row;
        }

        private void BuildPowerFields(VisualElement section)
        {
            var power = combatProfileForm.Integer(
                "Power",
                "power.value",
                entry => entry.power?.value ?? 0,
                (entry, value) =>
                {
                    if (entry.power != null)
                    {
                        entry.power.value = value;
                    }
                });
            power.tooltip = "The Mob Power the profile is written from, before the multiplier, "
                + WorldActorCombatRules.MinimumPower + " to " + WorldActorCombatRules.MaximumPower
                + ". The weights below divide it; the values round to whole numbers, so the Result differs a little.";
            section.Add(power);
            var spread = combatProfileForm.Integer(
                "Damage Spread %",
                "power.damageSpreadPercent",
                entry => entry.power?.damageSpreadPercent ?? 0,
                (entry, value) =>
                {
                    if (entry.power != null)
                    {
                        entry.power.damageSpreadPercent = value;
                    }
                });
            spread.tooltip = "The damage range is the average hit minus and plus this percent of it, 0 to "
                + WorldActorCombatRules.MaximumDamageSpreadPercent + ".";
            section.Add(spread);
            var hint = ContentToolStyles.CreateHint(
                "Drag a handle to give a part more or less of the Power. A part's share is its weight over the sum of the weights, "
                    + "and the defensive and offensive sides keep the Power whatever the split. Health and damage keep at least 1; "
                    + "a stat at 0 gets nothing and is left out of the file.");
            combatProfileForm.Register("power.weights", hint);
            section.Add(hint);
            foreach (var part in WorldActorPowerPartIds.All)
            {
                section.Add(BuildPartRow(part));
            }
        }

        // One part: its name, a handle for its weight from 0 or 1 to 100, the weight as a number,
        // its share of the Power, and the final value it gives, such as "Health 50 50 % 140".
        private VisualElement BuildPartRow(string part)
        {
            var row = new VisualElement();
            row.AddToClassList(ContentToolStyles.Row);
            var partLabel = new Label(PartName(part));
            partLabel.style.width = PartLabelWidth;
            row.Add(partLabel);
            var lowest = WorldActorCombatProfileEditing.IsRequired(part) ? 1 : 0;
            var handle = new SliderInt(lowest, WorldActorCombatProfileEditing.HandleMaximumWeight)
            {
                tooltip = WorldActorCombatProfileEditing.IsRequired(part)
                    ? "The weight of " + PartName(part) + ". It stops at 1, because a Mob without it has no Power."
                    : "The weight of " + PartName(part) + ". At 0 the Mob does not have it."
            };
            handle.style.flexGrow = 1f;
            row.Add(handle);
            var number = new IntegerField { isDelayed = true, tooltip = "The weight as a number, up to " + WorldActorCombatRules.MaximumPowerWeight + "." };
            number.style.width = PartNumberWidth;
            row.Add(number);
            var share = new Label();
            share.style.width = PartShareWidth;
            share.tooltip = "The part's share of the Power.";
            row.Add(share);
            var value = new Label();
            value.style.width = PartValueWidth;
            value.tooltip = "What the part gives the Mob, after the multiplier.";
            row.Add(value);

            // A drag is one undo step: its first change starts the step and the others join it.
            var dragging = false;
            var dragStepStarted = false;
            handle.RegisterCallback<PointerDownEvent>(_ =>
            {
                dragging = true;
                dragStepStarted = false;
            }, TrickleDown.TrickleDown);
            handle.RegisterCallback<PointerUpEvent>(_ => dragging = false, TrickleDown.TrickleDown);
            handle.RegisterValueChangedCallback(change =>
            {
                var continueStep = dragging && dragStepStarted;
                dragStepStarted = dragging;
                SetPowerWeight(part, change.newValue, continueStep);
            });
            number.RegisterValueChangedCallback(change => SetPowerWeight(part, change.newValue));
            combatProfileForm.Watch(() =>
            {
                var profile = SelectedCombatProfile;
                var weight = WorldActorCombatProfileEditing.WeightOf(profile, part);
                var total = (profile?.power?.weights ?? Array.Empty<WorldActorEditorCombatPowerWeight>())
                    .Sum(entry => (long)(entry?.weight ?? 0));
                handle.SetValueWithoutNotify(Math.Min(weight, WorldActorCombatProfileEditing.HandleMaximumWeight));
                number.SetValueWithoutNotify(weight);
                share.text = total == 0 ? "0 %" : (weight * 100m / total).ToString("0.#", Invariant) + " %";
                value.text = weight == 0 ? "-" : PartValueText(part);
            });
            combatProfileForm.Register("power.weights." + part, row);
            return row;
        }

        private string PartValueText(string part)
        {
            var compiled = shownCompiledProfile;
            if (compiled == null)
            {
                return "-";
            }

            if (string.Equals(part, WorldActorPowerPartIds.Health, StringComparison.Ordinal))
            {
                return compiled.MaximumHealth.ToString(Invariant);
            }

            if (string.Equals(part, WorldActorPowerPartIds.Damage, StringComparison.Ordinal))
            {
                return compiled.MinimumDamage.ToString(Invariant) + "-" + compiled.MaximumDamage.ToString(Invariant);
            }

            var stat = (compiled.Stats ?? Array.Empty<ItemStatValueEntry>())
                .FirstOrDefault(entry => string.Equals(entry.StatId, part, StringComparison.Ordinal));
            return stat == null ? "-" : stat.Value.ToString(Invariant);
        }

        // The final values and the Mob Power, from the compiled profile.
        private VisualElement BuildCombatProfileResult()
        {
            var section = ContentToolStyles.CreateSection("Result");
            combatProfileResult = section;
            var health = AddResultLine(section, "Health", "The health after the multiplier.");
            var damage = AddResultLine(section, "Damage", "The damage range after the multiplier, and the attack interval.");
            var perSecond = AddResultLine(section, "Damage Per Second", "The middle of the damage range over the attack interval.");
            var stats = AddResultLine(section, "Stats", "Each stat after the multiplier; the chances stay as written.");
            mobPowerLabel = AddResultLine(
                section,
                "Mob Power",
                "The Gear Power a balanced character needs for an even auto attack fight. Only the content tools show it.");
            var problem = ContentToolStyles.CreateHint("The profile has a problem, which the problems panel names, so there is no result.");
            section.Add(problem);
            section.Add(ContentToolStyles.CreateHint("Players never see the Mob Power; nothing of it reaches the game."));
            combatProfileForm.Watch(() =>
            {
                var compiled = shownCompiledProfile;
                problem.style.display = compiled == null ? DisplayStyle.Flex : DisplayStyle.None;
                if (compiled == null)
                {
                    health.text = damage.text = perSecond.text = stats.text = mobPowerLabel.text = "-";
                    return;
                }

                health.text = compiled.MaximumHealth.ToString(Invariant);
                damage.text = compiled.MinimumDamage.ToString(Invariant) + "-" + compiled.MaximumDamage.ToString(Invariant)
                    + " every " + compiled.AttackIntervalSeconds.ToString(Invariant) + " s";
                perSecond.text = ((compiled.MinimumDamage + compiled.MaximumDamage) / (2m * (decimal)compiled.AttackIntervalSeconds))
                    .ToString("0.00", Invariant);
                stats.text = compiled.Stats == null || compiled.Stats.Length == 0
                    ? "none"
                    : string.Join(", ", compiled.Stats.Select(stat => PartName(stat.StatId) + " " + stat.Value.ToString(Invariant)));
                mobPowerLabel.text = FormatMobPower(WorldActorCombatProfileEditing.MobPowerTenths(compiled, workspace?.ItemCatalog));
            });
            return section;
        }

        private static Label AddResultLine(VisualElement section, string title, string tooltip)
        {
            var row = new VisualElement { tooltip = tooltip };
            row.AddToClassList(ContentToolStyles.Row);
            var titleLabel = new Label(title);
            titleLabel.style.width = 160f;
            var value = new Label("-");
            value.style.unityFontStyleAndWeight = UnityEngine.FontStyle.Bold;
            row.Add(titleLabel);
            row.Add(value);
            section.Add(row);
            return value;
        }

        // The Mob Power with one decimal, as the Mob table writes it, or "-".
        private static string FormatMobPower(long? tenths)
        {
            return tenths == null ? "-" : (tenths.Value / 10m).ToString("0.0", Invariant);
        }

        private string CombatProfilePowerText(WorldActorEditorCombatProfile profile)
        {
            var itemCatalog = workspace?.ItemCatalog;
            return FormatMobPower(WorldActorCombatProfileEditing.MobPowerTenths(
                WorldActorCombatProfileEditing.Compile(profile, itemCatalog),
                itemCatalog));
        }

        // The compiled stat catalog keeps its display names in the text table, so a part's name
        // is its id in words, such as "Magic Defense" for magic_defense.
        private static string PartName(string part)
        {
            return string.Join(" ", (part ?? string.Empty)
                .Split(new[] { '_' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(word => char.ToUpperInvariant(word[0]) + word.Substring(1)));
        }

        private IEnumerable<(string Value, string Label)> MobStatOptions()
        {
            return GearStatIds.MobStats.Select(id => (id, PartName(id)));
        }

        private static WorldActorEditorStatValue CombatStatAt(WorldActorEditorCombatProfile profile, int position)
        {
            var stats = profile.stats;
            return stats != null && position < stats.Length ? stats[position] : null;
        }

        private WorldActorEditorCombatProfile CreateDefaultCombatProfile()
        {
            return new WorldActorEditorCombatProfile
            {
                maximumHealth = 100,
                attackStyle = CombatStyleIds.Melee,
                attackDamageType = DamageTypeIds.Normal,
                minimumDamage = 3,
                maximumDamage = 6,
                attackIntervalSeconds = 2f,
                attackRange = 2f,
                stats = Array.Empty<WorldActorEditorStatValue>(),
                statMultiplierPercent = 100
            };
        }

        private WorldActorEditorCombatProfile[] CombatProfiles()
        {
            return workspace?.Catalog.combatProfiles ?? Array.Empty<WorldActorEditorCombatProfile>();
        }

        private WorldActorEditorDefinition[] UsersOf(string profileId)
        {
            return (workspace?.Catalog.actors ?? Array.Empty<WorldActorEditorDefinition>())
                .Where(actor => !string.IsNullOrEmpty(profileId) && string.Equals(actor?.combatProfileId, profileId, StringComparison.Ordinal))
                .ToArray();
        }

        private static string ActorName(WorldActorEditorDefinition actor)
        {
            return string.IsNullOrEmpty(actor.displayName) ? actor.id : actor.displayName + " (" + actor.id + ")";
        }

        // The findings about combat profiles, with a part's finding moved from its place in the
        // weights to its handle: "power.weights[1]" of a profile whose second weight is damage
        // becomes "power.weights.damage".
        private IReadOnlyList<ContentIssue> CombatProfileIssues()
        {
            return issues
                .Where(issue => IsCombatProfileKey(issue.EntityKey))
                .Select(issue => new ContentIssue(issue.EntityKey, CombatProfileField(issue), issue.Message, issue.Severity))
                .ToArray();
        }

        private string CombatProfileField(ContentIssue issue)
        {
            var match = WeightPath.Match(issue.Field);
            if (!match.Success
                || !WorldActorEditorIssues.TrySplitKey(issue.EntityKey, out _, out var id)
                || !int.TryParse(match.Groups["index"].Value, NumberStyles.None, Invariant, out var index))
            {
                return issue.Field;
            }

            var weights = CombatProfiles().FirstOrDefault(profile => string.Equals(profile?.id, id, StringComparison.Ordinal))?.power?.weights;
            var part = weights != null && index < weights.Length ? weights[index]?.part : null;
            return WorldActorPowerPartIds.IsKnown(part) ? "power.weights." + part : issue.Field;
        }

        private static bool IsCombatProfileKey(string key)
        {
            return WorldActorEditorIssues.TrySplitKey(key, out var collection, out _)
                && collection == WorldActorEditorIssues.CombatProfiles;
        }

        private ContentIssueSeverity? CombatProfileIssueState(WorldActorEditorCombatProfile profile)
        {
            var key = CombatProfileKey(profile);
            var related = issues.Where(issue => string.Equals(issue.EntityKey, key, StringComparison.Ordinal)).ToArray();
            if (related.Length == 0)
            {
                return null;
            }

            return related.Any(issue => issue.Severity == ContentIssueSeverity.Error)
                ? ContentIssueSeverity.Error
                : ContentIssueSeverity.Warning;
        }

        private bool TryShowCombatProfileIssue(ContentIssue issue)
        {
            if (!IsCombatProfileKey(issue.EntityKey))
            {
                return false;
            }

            if (!showCombatProfiles)
            {
                ShowCombatProfiles(true);
            }

            combatProfileList.Select(new[] { issue.EntityKey });
            var field = combatProfileForm?.FindField(CombatProfileField(issue));
            if (field != null)
            {
                toolLayout.Detail.ScrollTo(field);
                field.Focus();
            }

            return true;
        }
    }
}
