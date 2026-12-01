using System;
using System.IO;
using System.Linq;
using Mmorpg.WorldData.Content;
using Mmorpg.WorldData.Editor;
using Mmorpg.WorldData.Editor.ContentTools;
using Mmorpg.WorldData.Editor.Items;
using Mmorpg.WorldData.Items;
using Mmorpg.WorldData.Items.Presentation;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.UIElements;

namespace Mmorpg.Client.Tests.EditMode
{
    public sealed class ItemCatalogEditorViewTests
    {
        private ContentUndoState undoState;

        [SetUp]
        public void CreateUndoState()
        {
            undoState = ContentUndoState.Create("Item Catalog View Test");
        }

        [TearDown]
        public void DestroyUndoState()
        {
            Undo.ClearUndo(undoState);
            UnityEngine.Object.DestroyImmediate(undoState);
        }

        [Test]
        public void ItemCatalogViewMapsLiveFindingsToFieldsAndUndoesBulkEdits()
        {
            var view = new ItemCatalogEditorView(
                new ItemCatalogEditorService(ItemCatalogEditorPaths.CreateDefault()),
                undoState,
                LoadCheckedInWorkspace);
            try
            {
                view.Load(false);
                Assert.That(view.ValidateLive(), Is.Empty, string.Join("\n", view.ValidateLive().Select(issue => issue.Message)));

                var targets = view.Workspace.Authoring.definitions
                    .Where(definition => definition.bag == null)
                    .Take(2)
                    .Select(definition => definition.id)
                    .ToArray();
                view.List.Select(targets);
                Assert.That(view.List.Selection.Count, Is.EqualTo(2));
                var weights = view.List.Selection.Select(definition => definition.unitWeight).ToArray();

                Assert.That(view.Form.TrySetValue("unitWeight", -1L), Is.True);

                var findings = view.ValidateLive();
                Assert.That(
                    findings.Where(issue => issue.Field == "unitWeight").Select(issue => issue.EntityKey),
                    Is.EquivalentTo(targets));
                Assert.That(view.HasUnsavedChanges, Is.True);

                Undo.PerformUndo();
                Assert.That(view.ValidateLive(), Is.Empty);
                Assert.That(view.HasUnsavedChanges, Is.False);
                Assert.That(
                    targets.Select(id => view.Workspace.Authoring.definitions.Single(definition => definition.id == id).unitWeight),
                    Is.EqualTo(weights));
            }
            finally
            {
                view.Dispose();
            }
        }

        [Test]
        public void ItemCatalogViewKeepsBakedDefinitionsWhenRemovingDrafts()
        {
            var view = new ItemCatalogEditorView(
                new ItemCatalogEditorService(ItemCatalogEditorPaths.CreateDefault()),
                undoState,
                LoadCheckedInWorkspace);
            try
            {
                view.Load(false);
                var baked = view.Workspace.Authoring.definitions[0].id;
                view.CreateDefinition();
                var draft = view.List.Selection.Single().id;
                view.List.Select(new[] { baked, draft });

                view.RemoveSelectedDrafts();

                var ids = view.Workspace.Authoring.definitions.Select(definition => definition.id).ToArray();
                Assert.That(ids, Does.Contain(baked));
                Assert.That(ids, Does.Not.Contain(draft));
                Assert.That(view.Workspace.FindPresentation(draft), Is.Null);
            }
            finally
            {
                view.Dispose();
            }
        }

        [Test]
        public void VendorModeEditsOffersAndMapsVendorFindingsToTheProfile()
        {
            var view = new ItemCatalogEditorView(
                new ItemCatalogEditorService(ItemCatalogEditorPaths.CreateDefault()),
                undoState,
                LoadCheckedInWorkspace);
            try
            {
                view.Load(false);
                view.ShowVendors(true);
                Assert.That(view.IsShowingVendors, Is.True);
                Assert.That(view.VendorList.Shown.Select(vendor => vendor.id), Is.EqualTo(new[] { "vendor.city_general_store" }));
                view.VendorList.Select(new[] { "vendor.city_general_store" });
                var vendor = view.VendorList.Selection.Single();
                var offers = vendor.offers.Select(offer => offer.definitionId).ToArray();

                Assert.That(view.VendorForm.TrySetValue("purchasePriceBasisPoints", 0), Is.True);
                var finding = view.ValidateLive().Single(issue => issue.EntityKey.StartsWith(ItemCatalogEditorView.VendorIssueKeyPrefix));
                Assert.That(finding.EntityKey, Is.EqualTo(ItemCatalogEditorView.VendorIssueKeyPrefix + "vendor.city_general_store"));
                Assert.That(finding.Field, Is.EqualTo("purchasePriceBasisPoints"));
                Undo.PerformUndo();
                Assert.That(view.ValidateLive(), Is.Empty);

                view.CreateVendor();
                var created = view.VendorList.Selection.Single();
                Assert.That(created.id, Is.EqualTo("vendor.new_vendor"));
                // A vendor that neither sells nor buys anything is reported until it does.
                Assert.That(
                    view.ValidateLive().Select(issue => issue.EntityKey),
                    Is.EqualTo(new[] { ItemCatalogEditorView.VendorIssueKeyPrefix + "vendor.new_vendor" }));
                Assert.That(
                    ItemCatalogEditorContent.CreateFiles(view.Workspace.Authoring).Keys,
                    Does.Contain(Path.Combine("vendors", "vendor.new_vendor.json")));
                Undo.PerformUndo();
                Assert.That(view.Workspace.Authoring.vendors.Select(value => value.id), Is.EqualTo(new[] { "vendor.city_general_store" }));
                Assert.That(view.Workspace.Authoring.vendors.Single().offers.Select(offer => offer.definitionId), Is.EqualTo(offers));
                Assert.That(view.HasUnsavedChanges, Is.False);
            }
            finally
            {
                view.Dispose();
            }
        }

        [Test]
        public void DefinitionValueAndToolKindsAreEditedLikeOtherFields()
        {
            var view = new ItemCatalogEditorView(
                new ItemCatalogEditorService(ItemCatalogEditorPaths.CreateDefault()),
                undoState,
                LoadCheckedInWorkspace);
            try
            {
                view.Load(false);
                view.List.Select(new[] { "tool.starter_pickaxe" });

                Assert.That(view.Form.TrySetValue("value", -5L), Is.True);
                Assert.That(
                    view.ValidateLive().Single(issue => issue.Field == "value").EntityKey,
                    Is.EqualTo("tool.starter_pickaxe"));
                Undo.PerformUndo();

                Assert.That(view.Form.TrySetFlag("toolKinds", "pickaxe", false), Is.True);
                Assert.That(view.Workspace.Authoring.definitions.Single(value => value.id == "tool.starter_pickaxe").toolKinds, Is.Empty);
                Undo.PerformUndo();
                Assert.That(view.ValidateLive(), Is.Empty);
            }
            finally
            {
                view.Dispose();
            }
        }

        [Test]
        public void StatsSectionEditsRowsAndMapsFindingsToThem()
        {
            var view = new ItemCatalogEditorView(
                new ItemCatalogEditorService(ItemCatalogEditorPaths.CreateDefault()),
                undoState,
                LoadCheckedInWorkspace);
            try
            {
                view.Load(false);
                view.List.Select(new[] { "armor.leather_jerkin" });
                ItemCatalogJsonStatValue[] Stats() =>
                    view.Workspace.Authoring.definitions.Single(value => value.id == "armor.leather_jerkin").stats;
                Assert.That(Stats().Select(stat => stat.statId), Is.EqualTo(new[] { GearStatIds.Health, GearStatIds.Armor }));

                Assert.That(view.Form.TrySetValue("stats[1].value", 0), Is.True);
                var finding = view.ValidateLive().Single();
                Assert.That((finding.EntityKey, finding.Field), Is.EqualTo(("armor.leather_jerkin", "stats[1].value")));
                Assert.That(view.Form.FindField(finding.Field), Is.Not.Null);
                Undo.PerformUndo();
                Assert.That(Stats()[1].value, Is.EqualTo(4));

                Assert.That(view.Form.TrySetValue("stats[1].statId", GearStatIds.Health), Is.True);
                Assert.That(
                    view.ValidateLive().Select(issue => (issue.EntityKey, issue.Field)),
                    Is.EqualTo(new[] { ("armor.leather_jerkin", "stats") }));
                Undo.PerformUndo();

                // A new row takes the first stat of the catalog that the item does not give yet.
                view.AddStat();
                Assert.That(Stats().Select(stat => (stat.statId, stat.value)), Is.EqualTo(new[]
                {
                    (GearStatIds.Health, 10),
                    (GearStatIds.Armor, 4),
                    (GearStatIds.Mana, 1)
                }));
                Assert.That(view.Form.TrySetValue("stats[2].value", -3), Is.True);
                Assert.That(view.ValidateLive(), Is.Empty);
                view.RemoveStat(0);
                Assert.That(Stats().Select(stat => stat.statId), Is.EqualTo(new[] { GearStatIds.Armor, GearStatIds.Mana }));

                Undo.PerformUndo();
                Undo.PerformUndo();
                Undo.PerformUndo();
                Assert.That(Stats().Select(stat => (stat.statId, stat.value)), Is.EqualTo(new[]
                {
                    (GearStatIds.Health, 10),
                    (GearStatIds.Armor, 4)
                }));
                Assert.That(view.HasUnsavedChanges, Is.False);
            }
            finally
            {
                view.Dispose();
            }
        }

        // Ammunition carries a damage range in two integer fields, and a finding about either number
        // marks the field that breaks the range. New ammunition data adds nothing.
        [Test]
        public void AmmunitionDamageFieldsEditTheRangeAndShowTheirFindings()
        {
            var view = new ItemCatalogEditorView(
                new ItemCatalogEditorService(ItemCatalogEditorPaths.CreateDefault()),
                undoState,
                LoadCheckedInWorkspace);
            try
            {
                view.Load(false);
                view.List.Select(new[] { "ammunition.bronze_arrow" });
                ItemCatalogJsonAmmunition Arrow() =>
                    view.Workspace.Authoring.definitions.Single(value => value.id == "ammunition.bronze_arrow").ammunition;
                Assert.That((Arrow().minimumDamage, Arrow().maximumDamage), Is.EqualTo((1, 3)));
                var minimumField = view.Form.FindField("ammunition.minimumDamage") as IntegerField;
                var maximumField = view.Form.FindField("ammunition.maximumDamage") as IntegerField;
                Assert.That(minimumField, Is.Not.Null);
                Assert.That(maximumField, Is.Not.Null);
                Assert.That((minimumField.label, minimumField.value), Is.EqualTo(("Minimum Damage", 1)));
                Assert.That((maximumField.label, maximumField.value), Is.EqualTo(("Maximum Damage", 3)));

                // A minimum below 0 is the minimum's finding.
                Assert.That(view.Form.TrySetValue("ammunition.minimumDamage", -1), Is.True);
                var minimumFinding = view.ValidateLive().Single();
                Assert.That(
                    (minimumFinding.EntityKey, minimumFinding.Field),
                    Is.EqualTo(("ammunition.bronze_arrow", "ammunition.minimumDamage")));
                view.Form.ApplyIssues(view.ValidateLive());
                Assert.That(minimumField.ClassListContains(ContentToolStyles.FieldError), Is.True);
                Assert.That(maximumField.ClassListContains(ContentToolStyles.FieldError), Is.False);
                Undo.PerformUndo();

                // A minimum above the maximum is the maximum's finding.
                Assert.That(view.Form.TrySetValue("ammunition.minimumDamage", 4), Is.True);
                var maximumFinding = view.ValidateLive().Single();
                Assert.That(
                    (maximumFinding.EntityKey, maximumFinding.Field),
                    Is.EqualTo(("ammunition.bronze_arrow", "ammunition.maximumDamage")));
                Assert.That(view.Form.FindField(maximumFinding.Field), Is.SameAs(maximumField));
                Undo.PerformUndo();

                // 0 to 0 adds nothing and is valid.
                Assert.That(view.Form.TrySetValue("ammunition.minimumDamage", 0), Is.True);
                Assert.That(view.Form.TrySetValue("ammunition.maximumDamage", 0), Is.True);
                Assert.That(view.ValidateLive(), Is.Empty);
                Assert.That((Arrow().minimumDamage, Arrow().maximumDamage), Is.EqualTo((0, 0)));
                Undo.PerformUndo();
                Undo.PerformUndo();
                Assert.That((Arrow().minimumDamage, Arrow().maximumDamage), Is.EqualTo((1, 3)));
                Assert.That(view.HasUnsavedChanges, Is.False);

                // New ammunition data starts at 0 to 0.
                view.List.Select(new[] { "material.iron_ore" });
                Assert.That(view.Form.TrySetValue("ammunition", true), Is.True);
                var created = view.Workspace.Authoring.definitions.Single(value => value.id == "material.iron_ore").ammunition;
                Assert.That((created.minimumDamage, created.maximumDamage), Is.EqualTo((0, 0)));
                Undo.PerformUndo();
                Assert.That(view.HasUnsavedChanges, Is.False);
            }
            finally
            {
                view.Dispose();
            }
        }

        // An item above the Gear Power ceiling of its required level gets one warning on its
        // Required Level field, which never blocks the compiler's validation or the save.
        [Test]
        public void AnItemAboveItsGearPowerCeilingIsWarnedAboutAndStillSaves()
        {
            var repositoryRoot = ItemCatalogEditorPaths.CreateDefault().RepositoryRoot;
            var temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "MmorpgItemCatalogViewTests",
                Guid.NewGuid().ToString("N"));
            var paths = new ItemCatalogEditorPaths(
                temporaryDirectory,
                Path.Combine(temporaryDirectory, "content"),
                Path.Combine(temporaryDirectory, "generated"),
                Path.Combine(temporaryDirectory, "presentation.json"));
            foreach (var file in ItemCatalogEditorContent.CreateFiles(LoadCheckedInWorkspace().Authoring))
            {
                var path = Path.Combine(paths.ItemsDirectory, file.Key);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, file.Value);
            }

            var view = new ItemCatalogEditorView(
                new ItemCatalogEditorService(
                    paths,
                    new ContentCompilerProcessRunner(repositoryRoot, ItemCatalogEditorService.CompilerToolName)),
                undoState,
                LoadCheckedInWorkspace);
            try
            {
                view.Load(false);
                view.List.Select(new[] { "armor.leather_jerkin" });
                Assert.That(view.ValidateLive(), Is.Empty);

                // 10 Health at 1 and 70 Armor at 2 are exactly the 150 of required level 1.
                Assert.That(view.Form.TrySetValue("stats[1].value", 70), Is.True);
                Assert.That(view.ValidateLive(), Is.Empty);

                // 71 Armor make 152.
                Assert.That(view.Form.TrySetValue("stats[1].value", 71), Is.True);
                var warning = view.ValidateLive().Single();
                Assert.That(
                    (warning.EntityKey, warning.Field, warning.Severity),
                    Is.EqualTo(("armor.leather_jerkin", "requiredCharacterLevel", ContentIssueSeverity.Warning)));
                Assert.That(
                    warning.Message,
                    Is.EqualTo("requiredCharacterLevel 1 allows Gear Power 150, and the item has 152."));

                // The compiler process validates it, prints the warning, and the save writes it.
                Assert.That(view.ValidateWithCompiler(), Is.True, view.StatusText);
                Assert.That(
                    view.StatusText,
                    Does.Contain("Warning: armor.leather_jerkin: required level 1 allows Gear Power 150, and the item has 152."));
                Assert.That(view.Save(false, (changes, bake) => true), Is.True, view.StatusText);
                Assert.That(
                    File.ReadAllText(ContentLayout.DefinitionPath(paths.ItemsDirectory, "armor.leather_jerkin")),
                    Does.Contain("\"value\": 71"));
                Assert.That(view.HasUnsavedChanges, Is.False);

                // The problems panel lists it, and the field shows the warning style, not the error style.
                Assert.That(
                    view.Issues.Select(issue => (issue.EntityKey, issue.Severity)),
                    Is.EqualTo(new[] { ("armor.leather_jerkin", ContentIssueSeverity.Warning) }));
                var field = view.Form.FindField("requiredCharacterLevel");
                Assert.That(field, Is.Not.Null);
                Assert.That(field.ClassListContains(ContentToolStyles.FieldWarning), Is.True);
                Assert.That(field.ClassListContains(ContentToolStyles.FieldError), Is.False);

                // Required level 2 allows 165.
                Assert.That(view.Form.TrySetValue("requiredCharacterLevel", 2), Is.True);
                Assert.That(view.ValidateLive(), Is.Empty);
                Undo.PerformUndo();
                Assert.That(view.ValidateLive().Single().Severity, Is.EqualTo(ContentIssueSeverity.Warning));

                // Lowering the stat removes it.
                Assert.That(view.Form.TrySetValue("stats[1].value", 70), Is.True);
                Assert.That(view.ValidateLive(), Is.Empty);
            }
            finally
            {
                view.Dispose();
                if (Directory.Exists(temporaryDirectory))
                {
                    Directory.Delete(temporaryDirectory, true);
                }
            }
        }

        private static ItemCatalogEditorWorkspace LoadCheckedInWorkspace()
        {
            var paths = ItemCatalogEditorPaths.CreateDefault();
            return new ItemCatalogEditorWorkspace(
                ItemCatalogEditorContent.Load(paths.ItemsDirectory),
                ItemCatalogEditorJson.DeserializeRuntime(File.ReadAllText(paths.RuntimePath)),
                ItemPresentationCatalogJson.Deserialize(File.ReadAllText(paths.PresentationPath)));
        }
    }
}
