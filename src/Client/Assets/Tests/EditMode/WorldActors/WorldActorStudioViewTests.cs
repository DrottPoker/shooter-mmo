using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Mmorpg.WorldData.Actors;
using Mmorpg.WorldData.Content;
using Mmorpg.WorldData.Editor.Actors;
using Mmorpg.WorldData.Editor.ContentTools;
using Mmorpg.WorldData.Items;
using Mmorpg.WorldData.Progression;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Mmorpg.Client.Tests.EditMode
{
    public sealed class WorldActorStudioViewTests
    {
        private const string LocalActorId = "npc.test_local_only";

        private ContentUndoState undoState;
        private FixtureWorldActorContent content;

        [SetUp]
        public void CreateUndoState()
        {
            undoState = ContentUndoState.Create("Actor Studio View Test");
            content = new FixtureWorldActorContent();
        }

        [TearDown]
        public void DestroyUndoState()
        {
            Undo.ClearUndo(undoState);
            UnityEngine.Object.DestroyImmediate(undoState);
            content.Dispose();
        }

        [Test]
        public void ActorStudioMapsLiveFindingsToFieldsAndUndoesBulkEdits()
        {
            var view = CreateView();
            try
            {
                view.Load(false);
                Assert.That(view.Issues, Is.Empty, string.Join("\n", view.Issues.Select(issue => issue.Message)));

                var mobs = MobKeys(view);
                view.List.Select(mobs);
                Assert.That(view.List.Selection.Count, Is.EqualTo(mobs.Length));
                var lifetimes = view.List.Selection.Select(actor => actor.corpseLifetimeSeconds).ToArray();

                Assert.That(view.Form.TrySetValue("corpseLifetimeSeconds", -1f), Is.True);

                var findings = WorldActorEditorIssues.Collect(view.Workspace);
                Assert.That(
                    findings.Where(issue => issue.Field == "corpseLifetimeSeconds").Select(issue => issue.EntityKey),
                    Is.EquivalentTo(mobs));
                Assert.That(view.HasUnsavedChanges, Is.True);

                Undo.PerformUndo();
                Assert.That(WorldActorEditorIssues.Collect(view.Workspace), Is.Empty);
                Assert.That(view.HasUnsavedChanges, Is.False);
                Assert.That(
                    view.Workspace.Catalog.actors.Where(actor => actor.kind == WorldActorKindIds.Mob).Select(actor => actor.corpseLifetimeSeconds),
                    Is.EqualTo(lifetimes));
            }
            finally
            {
                view.Dispose();
            }
        }

        // A Mob's level is edited in the Combat And Lifecycle section and checked live.
        [Test]
        public void MobLevelIsEditableAndOutOfBoundsLevelsAreFindings()
        {
            var view = CreateView();
            try
            {
                view.Load(false);
                var wolf = view.Workspace.Catalog.actors.Single(actor => actor.id == "mob.feral_wolf");
                Assert.That(wolf.level, Is.EqualTo(2));
                view.List.Select(new[] { WorldActorStudioView.Key(wolf) });

                Assert.That(view.Form.TrySetValue("level", 7), Is.True);
                wolf = view.Workspace.Catalog.actors.Single(actor => actor.id == "mob.feral_wolf");
                Assert.That(wolf.level, Is.EqualTo(7));
                Assert.That(WorldActorEditorIssues.Collect(view.Workspace), Is.Empty);

                Assert.That(view.Form.TrySetValue("level", 0), Is.True);
                Assert.That(
                    WorldActorEditorIssues.Collect(view.Workspace)
                        .Where(issue => issue.Field == "level")
                        .Select(issue => issue.EntityKey),
                    Is.EquivalentTo(new[] { WorldActorStudioView.Key(wolf) }));
            }
            finally
            {
                view.Dispose();
            }
        }

        // A Mob's experience percent is edited next to its level and checked live.
        [Test]
        public void MobExperiencePercentIsEditableAndOutOfBoundsPercentsAreFindings()
        {
            var view = CreateView();
            try
            {
                view.Load(false);
                var alpha = view.Workspace.Catalog.actors.Single(actor => actor.id == "mob.feral_alpha");
                Assert.That(alpha.experiencePercent, Is.EqualTo(500));
                view.List.Select(new[] { WorldActorStudioView.Key(alpha) });

                Assert.That(view.Form.TrySetValue("experiencePercent", 0), Is.True);
                alpha = view.Workspace.Catalog.actors.Single(actor => actor.id == "mob.feral_alpha");
                Assert.That(alpha.experiencePercent, Is.Zero);
                Assert.That(WorldActorEditorIssues.Collect(view.Workspace), Is.Empty);

                Assert.That(view.Form.TrySetValue("experiencePercent", ProgressionRulesFormat.MaximumMobExperiencePercent + 1), Is.True);
                Assert.That(
                    WorldActorEditorIssues.Collect(view.Workspace)
                        .Where(issue => issue.Field == "experiencePercent")
                        .Select(issue => issue.EntityKey),
                    Is.EquivalentTo(new[] { WorldActorStudioView.Key(alpha) }));
            }
            finally
            {
                view.Dispose();
            }
        }

        [Test]
        public void ChangingKindKeepsTheActorValidAndReportsSpawnsItBreaks()
        {
            var view = CreateView();
            try
            {
                view.Load(false);
                var wolf = view.Workspace.Catalog.actors.Single(actor => actor.id == "mob.feral_wolf");
                view.List.Select(new[] { WorldActorStudioView.Key(wolf) });

                Assert.That(view.Form.TrySetValue("kind", WorldActorKindIds.Npc), Is.True);

                wolf = view.Workspace.Catalog.actors.Single(actor => actor.id == "mob.feral_wolf");
                Assert.That(wolf.damagePolicy, Is.EqualTo(WorldActorDamagePolicyIds.Invulnerable));
                Assert.That(wolf.activityProfileId, Is.Empty);
                Assert.That(wolf.corpseLifetimeSeconds, Is.Zero);
                Assert.That(wolf.level, Is.Zero);
                Assert.That(wolf.experiencePercent, Is.Zero);
                var presentation = view.Workspace.Catalog.presentationArchetypes.Single(value => value.id == wolf.presentationArchetypeId);
                Assert.That(presentation.actorKind, Is.EqualTo(WorldActorKindIds.Npc));

                var findings = WorldActorEditorIssues.Collect(view.Workspace);
                Assert.That(findings.Where(issue => issue.EntityKey.StartsWith(WorldActorEditorIssues.Actors + "/")), Is.Empty);
                Assert.That(
                    findings.Select(issue => issue.EntityKey),
                    Does.Contain(WorldActorEditorIssues.Key(WorldActorEditorIssues.SpawnAreas, "local.feral_wolves")));
            }
            finally
            {
                view.Dispose();
            }
        }

        [Test]
        public void RenamingUpdatesLocalSpawnsInOneStepAndKeepsActorsOtherWorldsPlace()
        {
            var view = CreateView();
            try
            {
                view.Load(false);

                Assert.That(view.RenameActor(LocalActorId, "npc.test_renamed"), Is.True);
                Assert.That(view.Workspace.Catalog.actors.Select(actor => actor.id), Does.Contain("npc.test_renamed"));
                Assert.That(view.Workspace.Spawns.spawnPoints.Last().actorId, Is.EqualTo("npc.test_renamed"));
                Assert.That(view.List.Selection.Single().id, Is.EqualTo("npc.test_renamed"));

                Undo.PerformUndo();
                Assert.That(view.Workspace.Catalog.actors.Select(actor => actor.id), Does.Contain(LocalActorId));
                Assert.That(view.Workspace.Spawns.spawnPoints.Last().actorId, Is.EqualTo(LocalActorId));

                Assert.That(view.RenameActor("npc.city_guard", "npc.city_watch"), Is.False);
                Assert.That(view.StatusText, Does.Contain("development-world-2"));
                Assert.That(view.Workspace.Catalog.actors.Select(actor => actor.id), Does.Contain("npc.city_guard"));
            }
            finally
            {
                view.Dispose();
            }
        }

        [Test]
        public void DeletingKeepsActorsThatSpawnsPlace()
        {
            var view = CreateView();
            try
            {
                view.Load(false);
                view.AddActor(WorldActorKindIds.Mob);
                var created = view.List.Selection.Single();
                var guard = view.Workspace.Catalog.actors.Single(actor => actor.id == "npc.city_guard");
                view.List.Select(new[] { WorldActorStudioView.Key(created), WorldActorStudioView.Key(guard) });
                string[] approved = null;

                view.DeleteSelected(ids =>
                {
                    approved = ids;
                    return true;
                });

                Assert.That(approved, Is.EqualTo(new[] { created.id }));
                var ids = view.Workspace.Catalog.actors.Select(actor => actor.id).ToArray();
                Assert.That(ids, Does.Contain("npc.city_guard"));
                Assert.That(ids, Does.Not.Contain(created.id));
                Assert.That(view.StatusType, Is.EqualTo(UnityEngine.UIElements.HelpBoxMessageType.Warning));
            }
            finally
            {
                view.Dispose();
            }
        }

        [Test]
        public void TagsAreAddedAndRemovedForEverySelectedActor()
        {
            var view = CreateView();
            try
            {
                view.Load(false);
                var npcs = view.Workspace.Catalog.actors
                    .Where(actor => actor.kind == WorldActorKindIds.Npc && actor.id != LocalActorId)
                    .Select(WorldActorStudioView.Key)
                    .ToArray();
                view.List.Select(npcs);

                view.AddTag("vip");
                Assert.That(view.List.Selection.Select(actor => actor.tags.Contains("vip")), Is.All.True);
                Assert.That(view.List.Selection.Select(actor => actor.tags), Is.All.Ordered);

                Assert.That(view.Form.TrySetFlag("tags", "vip", false), Is.True);
                Assert.That(view.List.Selection.Select(actor => actor.tags.Contains("vip")), Is.All.False);
            }
            finally
            {
                view.Dispose();
            }
        }

        [Test]
        public void NewResourceNodeGetsOneGatheringCapabilityWithAResourceProfile()
        {
            var view = CreateView();
            try
            {
                view.Load(false);
                view.AddActor(WorldActorKindIds.ResourceNode);
                var node = view.List.Selection.Single();

                Assert.That(node.kind, Is.EqualTo(WorldActorKindIds.ResourceNode));
                Assert.That(node.damagePolicy, Is.EqualTo(WorldActorDamagePolicyIds.Invulnerable));
                Assert.That(node.factionId, Is.EqualTo("world"));
                Assert.That(node.presentationArchetypeId, Is.EqualTo("resource.iron_vein"));
                var capability = node.capabilities.Single();
                Assert.That(capability.kind, Is.EqualTo(WorldActorCapabilityKindIds.Gathering));
                Assert.That(capability.profileId, Is.EqualTo("resource.iron_vein"));
                // A resource node blocks movement from the start.
                Assert.That(node.collisionBounds.sizeX, Is.EqualTo(1.2f));
                Assert.That(node.collisionBounds.sizeY, Is.EqualTo(1f));
                Assert.That(
                    WorldActorEditorIssues.Collect(view.Workspace).Where(issue => issue.EntityKey == WorldActorStudioView.Key(node)),
                    Is.Empty);

                // A zero height never blocks, and the field shows the compiler's finding.
                Assert.That(view.Form.TrySetValue("collisionBounds.size", new Vector3(1.2f, 0f, 1.2f)), Is.True);
                Assert.That(
                    WorldActorEditorIssues.Collect(view.Workspace)
                        .Where(issue => issue.EntityKey == WorldActorStudioView.Key(node))
                        .Select(issue => issue.Field),
                    Does.Contain("collisionBounds.sizeY"));

                // A vendor capability names a vendor profile of the compiled item catalog.
                Assert.That(view.Workspace.ItemReferences.vendors.Select(vendor => vendor.id), Does.Contain("vendor.city_general_store"));
                var services = view.Workspace.Catalog.actors.Single(actor => actor.id == "npc.city_services");
                Assert.That(
                    services.capabilities.Single(value => value.kind == WorldActorCapabilityKindIds.Vendor).profileId,
                    Is.EqualTo("vendor.city_general_store"));

                Assert.That(view.Form.TrySetValue("kind", WorldActorKindIds.Npc), Is.True);
                node = view.Workspace.Catalog.actors.Single(actor => actor.id == node.id);
                Assert.That(node.capabilities, Is.Empty);
                Assert.That(node.collisionBounds.IsNone, Is.True);
                Assert.That(WorldActorEditorIssues.Collect(view.Workspace).Where(issue => issue.EntityKey == WorldActorStudioView.Key(node)), Is.Empty);
            }
            finally
            {
                view.Dispose();
            }
        }

        // The mode switch lists the combat profiles and shows the selected one, and the Result
        // shows the Mob Power that MobPower computes for every compiled profile.
        [Test]
        public void CombatProfilesModeListsTheProfilesAndShowsTheirMobPower()
        {
            var view = CreateView();
            try
            {
                view.Load(false);
                view.ShowCombatProfiles(true);

                Assert.That(view.IsShowingCombatProfiles, Is.True);
                Assert.That(view.CombatProfileList.Shown.Select(profile => profile.id),
                    Is.EquivalentTo(new[] { "mob.feral_alpha", "mob.feral_wolf", "mob.rabbit", "mob.reef_crab", "mob.scorpion" }));
                Assert.That(view.CombatProfileList.Selection.Single().id, Is.EqualTo("mob.feral_alpha"));
                Assert.That(view.CombatProfileMobPowerText, Is.EqualTo("129.2"));
                Assert.That(view.CombatProfileResultText, Does.Contain("Health 240").And.Contain("Damage 7-12 every 2.4 s").And.Contain("Damage Per Second 3.96"));

                var items = view.Workspace.ItemCatalog;
                foreach (var compiled in view.Workspace.Compile().Catalog.CombatProfiles)
                {
                    view.CombatProfileList.Select(new[] { WorldActorEditorIssues.Key(WorldActorEditorIssues.CombatProfiles, compiled.Id) });
                    Assert.That(view.CombatProfileForm.Targets.Single().id, Is.EqualTo(compiled.Id));
                    Assert.That(
                        view.CombatProfileMobPowerText,
                        Is.EqualTo((MobPower.OfProfile(compiled, items.Stats, items.StatRules) / 10m).ToString("0.0", CultureInfo.InvariantCulture)),
                        compiled.Id);
                }

                Assert.That(view.CombatProfileMobPowerText, Is.EqualTo("28.1"));
                view.ShowCombatProfiles(false);
                Assert.That(view.IsShowingCombatProfiles, Is.False);
                Assert.That(view.Form.Targets, Is.Not.Empty);
            }
            finally
            {
                view.Dispose();
            }
        }

        // An edited value changes the Result at once and the file after a save, undo restores
        // it, and a profile that was not edited keeps its exact text in catalog.json.
        [Test]
        public void EditingACombatProfileChangesTheResultAndOnlyItsTextInTheFile()
        {
            var view = new WorldActorStudioView(new WorldActorEditorService(content.Paths), undoState);
            try
            {
                view.Load(false);
                view.ShowCombatProfiles(true);
                SelectCombatProfile(view, "mob.feral_alpha");
                var catalogPath = ContentLayout.CatalogPath(content.Paths.ActorsDirectory);
                var before = File.ReadAllText(catalogPath);

                Assert.That(view.CombatProfileForm.TrySetValue("maximumHealth", 300), Is.True);
                Assert.That(view.CombatProfileResultText, Does.Contain("Health 300"));
                Assert.That(view.CombatProfileMobPowerText, Is.Not.EqualTo("129.2"));
                Undo.PerformUndo();
                Assert.That(view.CombatProfileList.Selection.Single().maximumHealth, Is.EqualTo(240));
                Assert.That(view.CombatProfileMobPowerText, Is.EqualTo("129.2"));
                Assert.That(view.HasUnsavedChanges, Is.False);

                Assert.That(view.CombatProfileForm.TrySetValue("maximumHealth", 300), Is.True);
                Assert.That(view.Save(_ => true), Is.True, view.StatusText);
                var after = File.ReadAllText(catalogPath);
                Assert.That(ProfileText(after, "mob.feral_alpha"), Does.Contain("\"maximumHealth\": 300,"));
                Assert.That(ProfileText(after, "mob.feral_wolf"), Is.EqualTo(ProfileText(before, "mob.feral_wolf")));
                Assert.That(after.Replace("\"maximumHealth\": 300,", "\"maximumHealth\": 240,"), Is.EqualTo(before));
                Assert.That(view.HasUnsavedChanges, Is.False);
            }
            finally
            {
                view.Dispose();
            }
        }

        // New copies the selected profile or makes a valid default; Remove refuses a profile that
        // an actor uses, and a rename takes the actors along in one undo step.
        [Test]
        public void CombatProfilesAreCreatedRemovedAndRenamedWithoutBreakingActors()
        {
            var view = CreateView();
            try
            {
                view.Load(false);
                view.ShowCombatProfiles(true);
                SelectCombatProfile(view, "mob.feral_alpha");

                view.CreateCombatProfile();
                var copy = view.CombatProfileList.Selection.Single();
                Assert.That(copy.id, Is.EqualTo("mob.feral_alpha.copy"));
                Assert.That((copy.maximumHealth, copy.minimumDamage, copy.maximumDamage), Is.EqualTo((240, 7, 12)));
                view.CombatProfileList.Select(Array.Empty<string>());
                view.CreateCombatProfile();
                var created = view.CombatProfileList.Selection.Single();
                Assert.That(created.id, Is.EqualTo("mob.new_profile"));
                Assert.That(view.ValidateLive(), Is.Empty, string.Join("\n", view.Issues.Select(issue => issue.Message)));
                Assert.That(view.CombatProfileMobPowerText, Is.Not.EqualTo("-"));

                view.RemoveSelectedCombatProfiles();
                Assert.That(view.Workspace.Catalog.combatProfiles.Select(profile => profile.id),
                    Is.EquivalentTo(new[] { "mob.feral_alpha", "mob.feral_wolf", "mob.rabbit", "mob.reef_crab", "mob.scorpion", "mob.feral_alpha.copy" }));

                SelectCombatProfile(view, "mob.feral_alpha");
                view.RemoveSelectedCombatProfiles();
                Assert.That(view.Workspace.Catalog.combatProfiles.Select(profile => profile.id), Does.Contain("mob.feral_alpha"));
                Assert.That(view.StatusType, Is.EqualTo(UnityEngine.UIElements.HelpBoxMessageType.Warning));
                Assert.That(view.StatusText, Does.Contain("Frostwolf Alpha (mob.feral_alpha)"));

                Assert.That(view.RenameCombatProfile("mob.feral_wolf", "mob.wolf"), Is.True);
                Assert.That(WolfProfileIds(view), Is.EqualTo(new[] { "mob.wolf", "mob.wolf" }));
                Assert.That(view.CombatProfileList.Selection.Single().id, Is.EqualTo("mob.wolf"));
                Assert.That(view.ValidateLive(), Is.Empty);
                Undo.PerformUndo();
                Assert.That(WolfProfileIds(view), Is.EqualTo(new[] { "mob.feral_wolf", "mob.feral_wolf" }));
                Assert.That(view.Workspace.Catalog.combatProfiles.Select(profile => profile.id), Does.Contain("mob.feral_wolf"));
                Assert.That(view.RenameCombatProfile("mob.feral_wolf", "mob.feral_alpha"), Is.False);
                Assert.That(view.StatusType, Is.EqualTo(UnityEngine.UIElements.HelpBoxMessageType.Error));
            }
            finally
            {
                view.Dispose();
            }
        }

        // A finding of the compiler marks the profile and its field, also the part of a profile
        // written from a Power, and the Result shows a dash.
        [Test]
        public void CompilerFindingsMarkTheCombatProfileAndItsField()
        {
            var view = CreateView();
            try
            {
                view.Load(false);
                view.ShowCombatProfiles(true);
                SelectCombatProfile(view, "mob.feral_alpha");
                var key = WorldActorEditorIssues.Key(WorldActorEditorIssues.CombatProfiles, "mob.feral_alpha");

                Assert.That(view.CombatProfileForm.TrySetValue("statMultiplierPercent", 0), Is.True);
                var finding = view.ValidateLive().Single();
                Assert.That((finding.EntityKey, finding.Field), Is.EqualTo((key, "statMultiplierPercent")));
                Assert.That(view.CombatProfileForm.FindField("statMultiplierPercent").ClassListContains(ContentToolStyles.FieldError), Is.True);
                Assert.That(view.CombatProfileMobPowerText, Is.EqualTo("-"));
                Assert.That(WorldActorEditorIssues.Describe(finding, view.Workspace), Does.StartWith("Combat profile 'mob.feral_alpha': "));
                Undo.PerformUndo();
                Assert.That(view.ValidateLive(), Is.Empty);

                // 10,000,000 split evenly gives far more health than a Mob may have.
                Assert.That(view.SetCombatProfileWrittenFromPower(true), Is.True, view.StatusText);
                Assert.That(view.CombatProfileForm.TrySetValue("power.value", WorldActorCombatRules.MaximumPower), Is.True);
                var healthFinding = view.ValidateLive().First(issue => issue.Message.Contains("(health)"));
                Assert.That(healthFinding.EntityKey, Is.EqualTo(key));
                Assert.That(healthFinding.Field, Does.StartWith("power.weights["));
                Assert.That(view.CombatProfileForm.FindField("power.weights.health").ClassListContains(ContentToolStyles.FieldError), Is.True);
                Assert.That(view.CombatProfileMobPowerText, Is.EqualTo("-"));
            }
            finally
            {
                view.Dispose();
            }
        }

        // Switching from values to a Power keeps the values within rounding, and back gives the
        // values that the Power gave; each switch is one undo step. A Mob of Power 0, here the
        // Frostwolf lowered to 10 health, has no Power that gives its values back, so its switch
        // is refused.
        [Test]
        public void SwitchingBetweenValuesAndPowerKeepsTheValuesAsOneUndoStepEach()
        {
            LowerTheFeralWolfToPowerZero();
            var view = CreateView();
            try
            {
                view.Load(false);
                view.ShowCombatProfiles(true);
                const string id = "mob.feral_alpha";
                SelectCombatProfile(view, id);
                var written = Compiled(view, id);

                Assert.That(view.SetCombatProfileWrittenFromPower(true), Is.True, view.StatusText);
                var profile = view.CombatProfileList.Selection.Single();
                Assert.That(profile.IsWrittenFromPower, Is.True);
                Assert.That((profile.maximumHealth, profile.minimumDamage, profile.maximumDamage, profile.stats.Length), Is.EqualTo((0, 0, 0, 0)));
                var fromPower = Compiled(view, id);
                Assert.That(fromPower.MaximumHealth, Is.EqualTo(written.MaximumHealth).Within(Math.Max(1, written.MaximumHealth / 50)), id);
                Assert.That(fromPower.MinimumDamage, Is.EqualTo(written.MinimumDamage).Within(1), id);
                Assert.That(fromPower.MaximumDamage, Is.EqualTo(written.MaximumDamage).Within(1), id);
                Assert.That(view.ValidateLive(), Is.Empty);

                Undo.PerformUndo();
                profile = view.CombatProfileList.Selection.Single();
                Assert.That(profile.IsWrittenFromPower, Is.False);
                Assert.That(Compiled(view, id).MaximumHealth, Is.EqualTo(written.MaximumHealth));
                Assert.That(view.HasUnsavedChanges, Is.False);

                Assert.That(view.SetCombatProfileWrittenFromPower(true), Is.True);
                var power = view.CombatProfileList.Selection.Single().power.value;
                Assert.That(view.SetCombatProfileWrittenFromPower(false), Is.True, view.StatusText);
                profile = view.CombatProfileList.Selection.Single();
                Assert.That(profile.IsWrittenFromPower, Is.False);
                var back = Compiled(view, id);
                Assert.That(
                    (back.MaximumHealth, back.MinimumDamage, back.MaximumDamage),
                    Is.EqualTo((fromPower.MaximumHealth, fromPower.MinimumDamage, fromPower.MaximumDamage)));
                Undo.PerformUndo();
                Assert.That(view.CombatProfileList.Selection.Single().power.value, Is.EqualTo(power));
                Undo.PerformUndo();
                Assert.That(view.CombatProfileList.Selection.Single().IsWrittenFromPower, Is.False);
                Assert.That(view.HasUnsavedChanges, Is.False);

                SelectCombatProfile(view, "mob.feral_wolf");
                var wolf = Compiled(view, "mob.feral_wolf");
                var before = CatalogText(view);
                var undoGroup = Undo.GetCurrentGroup();
                Assert.That(view.CombatProfileMobPowerText, Is.EqualTo("0.0"));

                Assert.That(view.SetCombatProfileWrittenFromPower(true), Is.False);
                var refused = view.CombatProfileList.Selection.Single();
                Assert.That(refused.IsWrittenFromPower, Is.False);
                Assert.That(
                    (refused.maximumHealth, refused.minimumDamage, refused.maximumDamage),
                    Is.EqualTo((wolf.MaximumHealth, wolf.MinimumDamage, wolf.MaximumDamage)));
                Assert.That(CatalogText(view), Is.EqualTo(before));
                Assert.That(Undo.GetCurrentGroup(), Is.EqualTo(undoGroup));
                Assert.That(view.HasUnsavedChanges, Is.False);
                Assert.That(
                    view.StatusText,
                    Is.EqualTo("The profile stays written with values. A Mob that any armed character beats has Power 0, so it cannot be written from a Power."));
            }
            finally
            {
                view.Dispose();
            }
        }

        // A multiplier can push the values that a Power gives over a content limit although the
        // written values stay under it. A switch to Power then either finds weights that still
        // compile or refuses and leaves the profile as it was; it never writes an invalid one.
        [Test]
        public void SwitchingToPowerNeverWritesAProfileThatItsMultiplierMakesInvalid()
        {
            var view = CreateView();
            try
            {
                view.Load(false);
                var itemCatalog = view.Workspace.ItemCatalog;
                foreach (var health in new[] { 10_000, 9_990, 9_950, 9_000 })
                {
                    var profile = new WorldActorEditorCombatProfile
                    {
                        id = "mob.near_the_limit",
                        attackStyle = "melee",
                        attackDamageType = "normal",
                        attackIntervalSeconds = 2f,
                        attackRange = 2f,
                        statMultiplierPercent = 10_000,
                        maximumHealth = health,
                        minimumDamage = 1,
                        maximumDamage = 21,
                        stats = Array.Empty<WorldActorEditorStatValue>()
                    };
                    Assert.That(
                        WorldActorCombatProfileEditing.Compile(profile, itemCatalog),
                        Is.Not.Null,
                        "written with values, health " + health);

                    var switched = WorldActorCombatProfileEditing.TryWriteFromPower(profile, itemCatalog, out var error);

                    if (switched)
                    {
                        Assert.That(profile.IsWrittenFromPower, Is.True);
                        Assert.That(
                            WorldActorCombatProfileEditing.Compile(profile, itemCatalog),
                            Is.Not.Null,
                            "written from a Power, health " + health);
                    }
                    else
                    {
                        Assert.That(error, Is.Not.Empty);
                        Assert.That(profile.IsWrittenFromPower, Is.False);
                        Assert.That(
                            (profile.maximumHealth, profile.minimumDamage, profile.maximumDamage),
                            Is.EqualTo((health, 1, 21)));
                    }
                }
            }
            finally
            {
                view.Dispose();
            }
        }

        // A handle changes its part's weight, the share and the Result follow at about the same
        // Power, a drag is one undo step, health and damage stop at 1, and a stat at 0 leaves
        // the file.
        [Test]
        public void WeightHandlesDivideThePowerAndADragIsOneUndoStep()
        {
            var view = CreateView();
            try
            {
                view.Load(false);
                view.ShowCombatProfiles(true);
                SelectCombatProfile(view, "mob.feral_alpha");
                Assert.That(view.SetCombatProfileWrittenFromPower(true), Is.True, view.StatusText);
                var power = decimal.Parse(view.CombatProfileMobPowerText, CultureInfo.InvariantCulture);
                var weightsBefore = WeightsText(view);
                var healthBefore = Compiled(view, "mob.feral_alpha").MaximumHealth;

                view.SetPowerWeight(WorldActorPowerPartIds.Health, 20);
                view.SetPowerWeight(WorldActorPowerPartIds.Health, 25, true);
                view.SetPowerWeight(WorldActorPowerPartIds.Health, 30, true);
                Assert.That(WorldActorCombatProfileEditing.WeightOf(view.CombatProfileList.Selection.Single(), WorldActorPowerPartIds.Health), Is.EqualTo(30));
                var damageWeight = WorldActorCombatProfileEditing.WeightOf(view.CombatProfileList.Selection.Single(), WorldActorPowerPartIds.Damage);
                Assert.That(ShareText(view, WorldActorPowerPartIds.Health), Is.EqualTo((30m * 100m / (30 + damageWeight)).ToString("0.#", CultureInfo.InvariantCulture) + " %"));
                Assert.That(Compiled(view, "mob.feral_alpha").MaximumHealth, Is.LessThan(healthBefore));
                Assert.That(decimal.Parse(view.CombatProfileMobPowerText, CultureInfo.InvariantCulture), Is.EqualTo(power).Within(power / 50m));
                Undo.PerformUndo();
                Assert.That(WeightsText(view), Is.EqualTo(weightsBefore));
                Assert.That(Compiled(view, "mob.feral_alpha").MaximumHealth, Is.EqualTo(healthBefore));

                view.SetPowerWeight(WorldActorPowerPartIds.Health, 0);
                view.SetPowerWeight(WorldActorPowerPartIds.Damage, 0);
                var profile = view.CombatProfileList.Selection.Single();
                Assert.That(WorldActorCombatProfileEditing.WeightOf(profile, WorldActorPowerPartIds.Health), Is.EqualTo(1));
                Assert.That(WorldActorCombatProfileEditing.WeightOf(profile, WorldActorPowerPartIds.Damage), Is.EqualTo(1));

                view.SetPowerWeight(GearStatIds.Armor, 10);
                Assert.That(CatalogText(view), Does.Contain("\"part\": \"armor\""));
                Assert.That(view.CombatProfileResultText, Does.Contain("Armor"));
                view.SetPowerWeight(GearStatIds.Armor, 0);
                Assert.That(view.CombatProfileList.Selection.Single().power.weights.Select(weight => weight.part), Is.EqualTo(new[] { "health", "damage" }));
                Assert.That(CatalogText(view), Does.Not.Contain("\"part\": \"armor\""));
            }
            finally
            {
                view.Dispose();
            }
        }

        private static void SelectCombatProfile(WorldActorStudioView view, string id)
        {
            view.CombatProfileList.Select(new[] { WorldActorEditorIssues.Key(WorldActorEditorIssues.CombatProfiles, id) });
            Assert.That(view.CombatProfileForm.Targets.Single().id, Is.EqualTo(id));
        }

        private static WorldActorCombatProfileDefinition Compiled(WorldActorStudioView view, string id)
        {
            var profile = view.Workspace.Catalog.combatProfiles.Single(value => value.id == id);
            var compiled = WorldActorCombatProfileEditing.Compile(profile, view.Workspace.ItemCatalog);
            Assert.That(compiled, Is.Not.Null, id);
            return compiled;
        }

        private static string[] WolfProfileIds(WorldActorStudioView view)
        {
            return view.Workspace.Catalog.actors
                .Where(actor => actor.id == "mob.feral_wolf" || actor.id == "mob.grey_wolf")
                .Select(actor => actor.combatProfileId)
                .ToArray();
        }

        private static string WeightsText(WorldActorStudioView view)
        {
            return string.Join(", ", view.CombatProfileList.Selection.Single().power.weights.Select(weight => weight.part + " " + weight.weight));
        }

        private static string ShareText(WorldActorStudioView view, string part)
        {
            var row = view.CombatProfileForm.FindField("power.weights." + part);
            return row.Query<Label>().ToList()
                .Single(label => label.tooltip == "The part's share of the Power.")
                .text;
        }

        // The Frostwolf with 10 health instead of 50: 1.3 x sqrt(10 x 72.2) - 50 is below 0, so
        // its Power is 0.
        private void LowerTheFeralWolfToPowerZero()
        {
            var catalogPath = ContentLayout.CatalogPath(content.Paths.ActorsDirectory);
            var text = File.ReadAllText(catalogPath);
            const string Wolf = "\"id\": \"mob.feral_wolf\",\n            \"maximumHealth\": 50,";
            Assert.That(text.Replace("\r\n", "\n"), Does.Contain(Wolf));
            File.WriteAllText(
                catalogPath,
                text.Replace("\r\n", "\n").Replace(Wolf, Wolf.Replace("50,", "10,")));
        }

        private static string CatalogText(WorldActorStudioView view)
        {
            return WorldActorEditorContent.CreateFiles(view.Workspace.Catalog)[ContentLayout.CatalogFileName];
        }

        // One combat profile's object in catalog.json, from its opening brace to its closing one.
        private static string ProfileText(string catalog, string id)
        {
            var profiles = catalog.IndexOf("\"combatProfiles\"", StringComparison.Ordinal);
            var idIndex = catalog.IndexOf("\"id\": \"" + id + "\"", profiles, StringComparison.Ordinal);
            Assert.That(idIndex, Is.GreaterThan(0), id);
            var start = catalog.LastIndexOf('{', idIndex);
            var end = catalog.IndexOf("\n        }", idIndex, StringComparison.Ordinal);
            return catalog.Substring(start, end - start + 10);
        }

        private WorldActorStudioView CreateView()
        {
            var service = new WorldActorEditorService(content.Paths);
            return new WorldActorStudioView(service, undoState, () => LoadWithLocalOnlyActor(service));
        }

        // The checked-in content plus an actor that only the edited World places.
        private static WorldActorEditorWorkspace LoadWithLocalOnlyActor(WorldActorEditorService service)
        {
            var workspace = service.Load();
            var actor = WorldActorEditorJson.Clone(workspace.Catalog.actors.Single(value => value.id == "npc.city_guard"));
            actor.id = LocalActorId;
            actor.capabilities = Array.Empty<WorldActorEditorCapability>();
            workspace.Catalog.actors = workspace.Catalog.actors.Concat(new[] { actor }).ToArray();
            workspace.Spawns.spawnPoints = workspace.Spawns.spawnPoints
                .Concat(new[]
                {
                    new WorldActorEditorSpawnPoint
                    {
                        id = "local.test_local_only",
                        actorId = LocalActorId,
                        patrolPathId = string.Empty
                    }
                })
                .ToArray();
            return workspace;
        }

        private static string[] MobKeys(WorldActorStudioView view)
        {
            return view.Workspace.Catalog.actors
                .Where(actor => actor.kind == WorldActorKindIds.Mob)
                .Select(WorldActorStudioView.Key)
                .ToArray();
        }
    }
}
