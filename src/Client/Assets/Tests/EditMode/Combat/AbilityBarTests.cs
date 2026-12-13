using System.IO;
using System.Linq;
using Mmorpg.Client.Combat;
using Mmorpg.Client.Core;
using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Abilities;
using Mmorpg.WorldData.Text;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // The model behind the ability bar: the client's ability catalog, the development bar, what
    // a slot shows and in which order, the distance to a target, the cooldowns left, and the use
    // that waits for the character to walk into range.
    public sealed class AbilityBarTests
    {
        private const string FireBolt = "ability.fire_bolt";
        private const string HeavyStrike = "ability.heavy_strike";
        private const string Mend = "ability.mend";
        private const ulong Wolf = 7;

        private static readonly MainHandWeapon Sword = new MainHandWeapon("blade", "melee", 6, 12, 1.5f);
        private static readonly MainHandWeapon Bow = new MainHandWeapon("bow", "ranged", 10, 18, 10f);
        private static readonly MainHandWeapon Staff = new MainHandWeapon("staff", "magic", 4, 8, 8f);

        private ClientAbilityCatalog catalog;

        public static string CatalogPath
        {
            get
            {
                return Path.GetFullPath(Path.Combine(
                    Application.dataPath,
                    "..",
                    "..",
                    "Shared",
                    "WorldData",
                    "Generated",
                    "Abilities",
                    "core.ability-catalog.json"));
            }
        }

        [OneTimeSetUp]
        public void LoadCatalog()
        {
            catalog = Load(FixtureTexts.CombatHud());
        }

        // The client reads the catalog that SimulationWorker runs with, in ordinal id order, with
        // the names and descriptions of the ability text table.
        [Test]
        public void TheCatalogLoadsTheCompiledAbilitiesInIdOrder()
        {
            Assert.That(catalog.Definitions.Select(definition => definition.Id), Is.EqualTo(new[] { FireBolt, HeavyStrike, Mend }));
            Assert.That(catalog.GlobalCooldownSeconds, Is.EqualTo(1.5f));
            Assert.That(catalog.Revision, Has.Length.EqualTo(64));
            Assert.That(catalog.TryGetDefinition(HeavyStrike, out var strike), Is.True);
            Assert.That(strike.CooldownSeconds, Is.EqualTo(12f));
            Assert.That(catalog.TryGetDefinition("ability.unknown", out _), Is.False);
            Assert.That(catalog.TryGetDefinition(null, out _), Is.False);
            Assert.That(catalog.GetDisplayName(FireBolt), Is.EqualTo("Fire Bolt"));
            Assert.That(catalog.GetDescription(Mend), Is.EqualTo("Closes the wounds of a friend, or your own."));
            Assert.That(catalog.GetDisplayName("ability.unknown"), Is.EqualTo("ability.unknown"));
            Assert.That(catalog.GetDescription("ability.unknown"), Is.Empty);

            Assert.That(ClientAbilityCatalog.TryValidateContent(File.ReadAllText(CatalogPath), out var header, out var error), Is.True, error);
            Assert.That(header.Id, Is.EqualTo(ClientContentKinds.CoreCatalogId));
            Assert.That(header.Revision, Is.EqualTo(catalog.Revision));
            var request = ClientAbilityCatalog.ContentRequest(File.ReadAllText(CatalogPath));
            Assert.That(request.Kind, Is.EqualTo(ClientContentKinds.AbilityCatalog));
            Assert.That(request.FormatVersion, Is.EqualTo(AbilityCatalogFormat.Version));
        }

        // A catalog that is missing, of another format, or not exactly what the compiler wrote
        // is refused with a reason, and the bar stays empty.
        [Test]
        public void TheCatalogRefusesAMissingForeignOrChangedFile()
        {
            var json = File.ReadAllText(CatalogPath);
            var texts = FixtureTexts.Ui();

            Assert.That(ClientAbilityCatalog.TryLoad(null, texts, out var loaded, out var error), Is.False);
            Assert.That(loaded, Is.Null);
            Assert.That(error, Is.Not.Empty);
            Assert.That(ClientAbilityCatalog.TryLoad("{", texts, out _, out error), Is.False);
            Assert.That(error, Is.Not.Empty);
            Assert.That(
                ClientAbilityCatalog.TryLoad(json.Replace("\"formatVersion\": 1", "\"formatVersion\": 99"), texts, out _, out error),
                Is.False);
            Assert.That(error, Does.Contain("99"));
            Assert.That(
                ClientAbilityCatalog.TryLoad(json.Replace("\"manaCost\": 12", "\"manaCost\": 13"), texts, out _, out error),
                Is.False,
                "A changed value no longer matches the revision.");
            Assert.That(error, Is.Not.Empty);
            Assert.That(ClientAbilityCatalog.TryLoad(json, null, out _, out error), Is.False);
            Assert.That(error, Is.Not.Empty);

            var empty = AbilityBar.CreateDevelopmentDefault(null);
            Assert.That(Enumerable.Range(0, AbilityBar.SlotCount).Select(index => empty[index]), Has.All.Null);
        }

        // The development bar holds every ability in ordinal id order from slot 1 and as many as
        // the ten slots take; the keys read 1 to 9 and then 0.
        [Test]
        public void TheDevelopmentBarFillsTheSlotsInIdOrder()
        {
            var bar = AbilityBar.CreateDevelopmentDefault(catalog);
            Assert.That(bar.Count, Is.EqualTo(10));
            Assert.That(
                Enumerable.Range(0, AbilityBar.SlotCount).Select(index => bar[index]),
                Is.EqualTo(new[] { FireBolt, HeavyStrike, Mend, null, null, null, null, null, null, null }));
            Assert.That(
                Enumerable.Range(0, AbilityBar.SlotCount).Select(AbilityBar.KeyLabel),
                Is.EqualTo(new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0" }));

            var runtime = catalog.Runtime;
            var many = new AbilityCatalogRuntimeDocument
            {
                FormatVersion = runtime.FormatVersion,
                CatalogId = runtime.CatalogId,
                GlobalCooldownSeconds = runtime.GlobalCooldownSeconds,
                Abilities = Enumerable.Range(0, 12)
                    .Select(index => CopyOf(runtime.Abilities[1], "ability.strike_" + index.ToString("00")))
                    .Reverse()
                    .ToArray()
            };
            AbilityCatalogCompiler.Stamp(many);
            var full = AbilityBar.CreateDevelopmentDefault(ClientAbilityCatalog.Create(many, null));
            Assert.That(
                Enumerable.Range(0, AbilityBar.SlotCount).Select(index => full[index]),
                Is.EqualTo(Enumerable.Range(0, 10).Select(index => "ability.strike_" + index.ToString("00"))));

            bar.Set(4, HeavyStrike);
            bar.Set(0, string.Empty);
            Assert.That((bar[0], bar[4]), Is.EqualTo(((string)null, HeavyStrike)));
        }

        [Test]
        public void ASlotShowsTheFirstStateThatHolds()
        {
            var strike = Ability(HeavyStrike);
            var ready = Context(weapon: Sword, distance: 1f);
            Assert.That(Evaluate(strike, ready), Is.EqualTo(AbilitySlotStatus.Ready));

            Assert.That(Evaluate(null, ready), Is.EqualTo(AbilitySlotStatus.Empty));

            // Dead, without a weapon, or with a weapon of another style.
            Assert.That(Evaluate(strike, Context(isDead: true, weapon: Sword, gcd: 1f), 6f), Is.EqualTo(AbilitySlotStatus.Unavailable));
            Assert.That(Evaluate(strike, Context(hasWeapon: false), 6f), Is.EqualTo(AbilitySlotStatus.Unavailable));
            Assert.That(Evaluate(strike, Context(weapon: Bow), 6f), Is.EqualTo(AbilitySlotStatus.Unavailable));

            // An ability that the worker answered as not available looks it, before its cooldown.
            Assert.That(Evaluate(Ability(Mend), Context(weapon: Sword), 0f, true), Is.EqualTo(AbilitySlotStatus.Unavailable));
            Assert.That(Evaluate(strike, ready, 6f, true), Is.EqualTo(AbilitySlotStatus.Unavailable));
            Assert.That(Evaluate(Ability(Mend), Context(weapon: Sword)), Is.EqualTo(AbilitySlotStatus.Ready), "The client never guesses it.");

            // The ability's own cooldown comes before the global cooldown, the mana, and the target.
            var cooling = AbilitySlotRules.Evaluate(strike, Context(weapon: Sword, gcd: 1f, target: 0), 6f, false);
            Assert.That(cooling.Status, Is.EqualTo(AbilitySlotStatus.OnCooldown));
            Assert.That(cooling.RemainingSeconds, Is.EqualTo(6f));
            Assert.That(cooling.Fraction, Is.EqualTo(0.5f).Within(1e-6f));

            var global = AbilitySlotRules.Evaluate(Ability(FireBolt), Context(weapon: Staff, mana: 0, gcd: 0.75f, target: 0), 0f, false);
            Assert.That(global.Status, Is.EqualTo(AbilitySlotStatus.GlobalCooldown));
            Assert.That(global.RemainingSeconds, Is.Zero);
            Assert.That(global.Fraction, Is.EqualTo(0.5f).Within(1e-6f));

            Assert.That(Evaluate(Ability(FireBolt), Context(weapon: Staff, mana: 11, target: 0)), Is.EqualTo(AbilitySlotStatus.NoMana));
            Assert.That(Evaluate(Ability(FireBolt), Context(weapon: Staff, mana: 12, distance: 9f)), Is.EqualTo(AbilitySlotStatus.Ready));
            Assert.That(Evaluate(strike, Context(weapon: Sword, target: 0)), Is.EqualTo(AbilitySlotStatus.NoTarget));
            Assert.That(Evaluate(strike, Context(weapon: Sword, hostile: false, distance: 1f)), Is.EqualTo(AbilitySlotStatus.WrongTarget));
            Assert.That(Evaluate(strike, Context(weapon: Sword, distance: 2f)), Is.EqualTo(AbilitySlotStatus.OutOfRange));
            Assert.That(Evaluate(strike, Context(weapon: Sword, distance: 1.5f)), Is.EqualTo(AbilitySlotStatus.Ready), "At the edge is in range.");
            Assert.That(Evaluate(strike, Context(weapon: Sword, distance: -1f)), Is.EqualTo(AbilitySlotStatus.Ready), "An unmeasured target is left to the worker.");
            Assert.That(Evaluate(Ability(FireBolt), Context(weapon: Staff, distance: 10.5f)), Is.EqualTo(AbilitySlotStatus.OutOfRange));
        }

        // A friendly ability needs no target and measures only a friendly one; an ability on the
        // caster alone is never out of range, and one without the global cooldown ignores it.
        [Test]
        public void TheTargetRuleDecidesWhatIsMeasured()
        {
            var mend = Ability(Mend);
            Assert.That(Evaluate(mend, Context(hasWeapon: false, target: 0)), Is.EqualTo(AbilitySlotStatus.Ready));
            Assert.That(Evaluate(mend, Context(hasWeapon: false, distance: 20f)), Is.EqualTo(AbilitySlotStatus.Ready));
            Assert.That(Evaluate(mend, Context(hasWeapon: false, hostile: false, distance: 20f)), Is.EqualTo(AbilitySlotStatus.OutOfRange));
            Assert.That(Evaluate(mend, Context(hasWeapon: false, hostile: false, distance: 9f)), Is.EqualTo(AbilitySlotStatus.Ready));

            var shout = new AbilityDefinition
            {
                Id = "ability.shout",
                CombatStyle = "none",
                TargetRule = AbilityTargetRuleIds.Self,
                Range = new AbilityRangeDefinition { Kind = AbilityRangeKindIds.None },
                GlobalCooldown = false,
                CooldownSeconds = 30f
            };
            Assert.That(Evaluate(shout, Context(hasWeapon: false, gcd: 1f, distance: 50f)), Is.EqualTo(AbilitySlotStatus.Ready));

            var aimed = new AbilityDefinition
            {
                Id = "ability.aimed_shot",
                CombatStyle = "ranged",
                WeaponRequirement = new AbilityWeaponRequirementDefinition { CombatStyle = string.Empty, WeaponFamilies = new[] { "bow" } },
                TargetRule = AbilityTargetRuleIds.Hostile,
                Range = new AbilityRangeDefinition { Kind = AbilityRangeKindIds.Weapon }
            };
            Assert.That(Evaluate(aimed, Context(weapon: Bow, distance: 9f)), Is.EqualTo(AbilitySlotStatus.Ready));
            Assert.That(Evaluate(aimed, Context(weapon: Sword, distance: 1f)), Is.EqualTo(AbilitySlotStatus.Unavailable));
            Assert.That(AbilitySlotRules.RangeOf(aimed, true, Bow), Is.EqualTo(10f));
            Assert.That(AbilitySlotRules.RangeOf(aimed, false, default(MainHandWeapon)), Is.Null);
            Assert.That(AbilitySlotRules.RangeOf(Ability(FireBolt), false, default(MainHandWeapon)), Is.EqualTo(10f));
            Assert.That(AbilitySlotRules.RangeOf(shout, true, Bow), Is.Null);
        }

        // The distance runs from the point to the nearest point of an upright cylinder of the
        // target's radius and height.
        [Test]
        public void TheDistanceIsMeasuredToTheTargetsBounds()
        {
            var root = new Vector3(10f, 2f, -4f);
            Assert.That(AbilityTargetDistance.To(new Vector3(13f, 2f, -4f), root, 0.5f, 2f), Is.EqualTo(2.5f).Within(1e-5f));
            Assert.That(AbilityTargetDistance.To(new Vector3(10f, 7f, -4f), root, 0.5f, 2f), Is.EqualTo(3f).Within(1e-5f));
            Assert.That(AbilityTargetDistance.To(new Vector3(10f, 3f, -3.8f), root, 0.5f, 2f), Is.Zero);
            Assert.That(AbilityTargetDistance.To(new Vector3(14f, -1f, -4f), root, 1f, 2f), Is.EqualTo(Mathf.Sqrt(18f)).Within(1e-5f));
        }

        // The seconds left come from the worker's end ticks and the server clock, and are 0 for
        // an ability without a running cooldown or before the clock is known.
        [Test]
        public void TheCooldownsLeftComeFromTheEndTicks()
        {
            var state = new RealtimeOwnerAbilityState(
                100,
                110,
                new[] { new RealtimeAbilityCooldown(HeavyStrike, 140), new RealtimeAbilityCooldown(FireBolt, 90) });
            var clock = new CombatServerClock(100, 0f, 20);

            Assert.That(AbilityClientController.GlobalCooldownSecondsLeft(state, clock), Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(AbilityClientController.CooldownSecondsLeft(state, clock, HeavyStrike), Is.EqualTo(2f).Within(1e-5f));
            Assert.That(AbilityClientController.CooldownSecondsLeft(state, clock, FireBolt), Is.Zero);
            Assert.That(AbilityClientController.CooldownSecondsLeft(state, clock, Mend), Is.Zero);
            Assert.That(AbilityClientController.CooldownSecondsLeft(null, clock, HeavyStrike), Is.Zero);
            Assert.That(AbilityClientController.CooldownSecondsLeft(state, default(CombatServerClock), HeavyStrike), Is.Zero);
            Assert.That(AbilityClientController.GlobalCooldownSecondsLeft(state, new CombatServerClock(100, 1f, 20)), Is.Zero);
            Assert.That(
                ManagedAllocations.Of(() => AbilityClientController.CooldownSecondsLeft(state, clock, HeavyStrike)),
                Is.Zero);
        }

        // Every slot of the bar is evaluated each frame, so the rules allocate nothing.
        [Test]
        public void EvaluatingTheSlotsAllocatesNothing()
        {
            var abilities = catalog.Definitions.ToArray();
            var context = Context(weapon: Sword, distance: 3f);
            var sink = 0;
            Assert.That(
                ManagedAllocations.Of(() =>
                {
                    for (var index = 0; index < abilities.Length; index++)
                    {
                        sink += (int)AbilitySlotRules.Evaluate(abilities[index], context, 0f, false).Status;
                    }
                }),
                Is.Zero);
            Assert.That(sink, Is.GreaterThan(0));
        }

        // The queued use waits while the character walks or the slot is out of range or on the
        // global cooldown, and goes once it stood still a moment in range.
        [Test]
        public void AQueuedUseGoesOnceInRangeAndStill()
        {
            var queue = new QueuedAbilityUse();
            Assert.That(queue.Update(Wolf, false, false, AbilitySlotStatus.Ready, 0f), Is.EqualTo(QueuedAbilityDecision.None));

            queue.Queue(1, HeavyStrike, Wolf, 10f);
            Assert.That((queue.IsQueued, queue.SlotIndex, queue.AbilityId, queue.TargetEntityId), Is.EqualTo((true, 1, HeavyStrike, Wolf)));
            Assert.That(queue.Update(Wolf, false, true, AbilitySlotStatus.OutOfRange, 10.5f), Is.EqualTo(QueuedAbilityDecision.None));
            Assert.That(queue.Update(Wolf, false, true, AbilitySlotStatus.Ready, 11f), Is.EqualTo(QueuedAbilityDecision.None), "Still walking.");
            Assert.That(queue.Update(Wolf, false, false, AbilitySlotStatus.OutOfRange, 11.5f), Is.EqualTo(QueuedAbilityDecision.None));
            Assert.That(queue.Update(Wolf, false, false, AbilitySlotStatus.GlobalCooldown, 11.8f), Is.EqualTo(QueuedAbilityDecision.None));
            Assert.That(queue.Update(Wolf, false, true, AbilitySlotStatus.Ready, 12f), Is.EqualTo(QueuedAbilityDecision.None));
            Assert.That(queue.Update(Wolf, false, false, AbilitySlotStatus.Ready, 12.1f), Is.EqualTo(QueuedAbilityDecision.None), "Settling.");
            Assert.That(
                queue.Update(Wolf, false, false, AbilitySlotStatus.Ready, 12.1f + QueuedAbilityUse.SettleSeconds + 0.01f),
                Is.EqualTo(QueuedAbilityDecision.Use));
            Assert.That((queue.IsQueued, queue.SlotIndex, queue.AbilityId), Is.EqualTo((false, -1, (string)null)));
            Assert.That(queue.Update(Wolf, false, false, AbilitySlotStatus.Ready, 13f), Is.EqualTo(QueuedAbilityDecision.None));

            // A state the worker refuses, such as no mana, is still sent once, for its answer.
            queue.Queue(1, HeavyStrike, Wolf, 20f);
            queue.Update(Wolf, false, false, AbilitySlotStatus.NoMana, 20f);
            Assert.That(queue.Update(Wolf, false, false, AbilitySlotStatus.NoMana, 20.5f), Is.EqualTo(QueuedAbilityDecision.Use));
        }

        // The queued use drops on another target and on death, and times out after the timeout;
        // a new press replaces it and Clear removes it.
        [Test]
        public void AQueuedUseDropsWhenItsReasonIsGone()
        {
            var queue = new QueuedAbilityUse();
            queue.Queue(1, HeavyStrike, Wolf, 0f);
            Assert.That(queue.Update(Wolf + 1, false, true, AbilitySlotStatus.OutOfRange, 0.1f), Is.EqualTo(QueuedAbilityDecision.Drop));
            Assert.That(queue.IsQueued, Is.False);

            queue.Queue(1, HeavyStrike, Wolf, 0f);
            Assert.That(queue.Update(0, false, true, AbilitySlotStatus.OutOfRange, 0.1f), Is.EqualTo(QueuedAbilityDecision.Drop), "A walk click releases the target.");

            queue.Queue(1, HeavyStrike, Wolf, 0f);
            Assert.That(queue.Update(Wolf, true, false, AbilitySlotStatus.Unavailable, 0.1f), Is.EqualTo(QueuedAbilityDecision.Drop));

            queue.Queue(1, HeavyStrike, Wolf, 0f);
            Assert.That(queue.Update(Wolf, false, true, AbilitySlotStatus.OutOfRange, QueuedAbilityUse.TimeoutSeconds), Is.EqualTo(QueuedAbilityDecision.None));
            Assert.That(
                queue.Update(Wolf, false, false, AbilitySlotStatus.OutOfRange, QueuedAbilityUse.TimeoutSeconds + 0.01f),
                Is.EqualTo(QueuedAbilityDecision.TimedOut),
                "An ability that stops short of its range drops at the timeout, which the bar reports.");
            Assert.That(queue.IsQueued, Is.False);

            queue.Queue(1, HeavyStrike, Wolf, 0f);
            queue.Queue(0, FireBolt, Wolf, 1f);
            Assert.That((queue.SlotIndex, queue.AbilityId), Is.EqualTo((0, FireBolt)));
            queue.Clear();
            Assert.That(queue.Update(Wolf, false, false, AbilitySlotStatus.Ready, 2f), Is.EqualTo(QueuedAbilityDecision.None));
        }

        public static ClientAbilityCatalog Load(TextCatalog texts)
        {
            Assert.That(ClientAbilityCatalog.TryLoad(File.ReadAllText(CatalogPath), texts, out var loaded, out var error), Is.True, error);
            return loaded;
        }

        private AbilityDefinition Ability(string abilityId)
        {
            Assert.That(catalog.TryGetDefinition(abilityId, out var definition), Is.True, abilityId);
            return definition;
        }

        private static AbilitySlotStatus Evaluate(AbilityDefinition ability, AbilitySlotContext context, float cooldown = 0f, bool knownNotAvailable = false)
        {
            return AbilitySlotRules.Evaluate(ability, context, cooldown, knownNotAvailable).Status;
        }

        private static AbilitySlotContext Context(
            bool isDead = false,
            int mana = 100,
            bool hasWeapon = true,
            MainHandWeapon weapon = default(MainHandWeapon),
            float gcd = 0f,
            ulong target = Wolf,
            bool hostile = true,
            float distance = 1f)
        {
            return new AbilitySlotContext(isDead, mana, hasWeapon, weapon, gcd, 1.5f, target, hostile, distance);
        }

        private static AbilityDefinition CopyOf(AbilityDefinition source, string abilityId)
        {
            return new AbilityDefinition
            {
                Id = abilityId,
                CombatStyle = source.CombatStyle,
                WeaponRequirement = source.WeaponRequirement,
                TargetRule = source.TargetRule,
                Range = source.Range,
                ManaCost = source.ManaCost,
                CastTimeSeconds = source.CastTimeSeconds,
                CooldownSeconds = source.CooldownSeconds,
                GlobalCooldown = source.GlobalCooldown,
                UsableWhileMoving = source.UsableWhileMoving,
                Effects = source.Effects
            };
        }
    }
}
