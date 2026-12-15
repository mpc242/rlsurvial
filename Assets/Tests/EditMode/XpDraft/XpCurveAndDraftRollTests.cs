using System.Collections.Generic;
using LastSpark.Core.Health;
using LastSpark.Core.Lifecycle;
using LastSpark.Core.Progression;
using LastSpark.Foundation.Config;
using LastSpark.Foundation.Events;
using LastSpark.Foundation.Pooling;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Tests.EditMode.XpDraft
{
    /// <summary>
    /// EditMode unit suite for Story 4-2 (<c>TR-xp-draft-002</c>, <c>ADR-0003</c>, <c>ADR-0006</c>):
    /// <c>xp_to_next_level</c> curve (<c>10 / 121 / 193</c>, floor <c>&gt;= 10</c>), <c>4+4</c> max Lv3 slot filtering,
    /// non-duplicate 3-card roll with <c>&gt;= 1</c> owned priority, Full Build Fallback cards (<c>Heal 20 HP</c>,
    /// <c>+8% Run Damage</c> capped at <c>2.0</c>, Alpha-gated <c>+15 Essence</c>), and immutable <see cref="RunFeatureFlags"/>.
    /// </summary>
    public sealed class XpCurveAndDraftRollTests
    {
        private readonly List<Object> createdObjects = new List<Object>();

        private sealed class FakeAutoWeaponService : IAutoWeaponService
        {
            private readonly Dictionary<string, int> damageBreakdown = new Dictionary<string, int>();
            public List<DraftCardDefinition> Candidates { get; } = new List<DraftCardDefinition>(16);
            public List<string> AppliedUpgrades { get; } = new List<string>();
            public int OwnedWeaponCount { get; set; }
            public int OwnedPassiveCount { get; set; }
            public float FallbackDamageBonus { get; private set; }

            public IReadOnlyList<DraftCardDefinition> GetEligibleUpgrades() => Candidates;

            public void ApplyUpgradeChoice(string upgradeId)
            {
                AppliedUpgrades.Add(upgradeId);
            }

            public void ApplyFallbackDamageBonus(float delta)
            {
                if (delta <= 0f)
                {
                    return;
                }

                FallbackDamageBonus = Mathf.Clamp(FallbackDamageBonus + delta, 0f, XpDraftService.MaxFallbackDamageBonus);
            }

            public IReadOnlyDictionary<string, int> GetWeaponDamageBreakdown() => damageBreakdown;

            public void ResetRun()
            {
                FallbackDamageBonus = 0f;
                AppliedUpgrades.Clear();
            }
        }

        [SetUp]
        public void SetUp()
        {
            GameEventBus.ClearAllListeners();
        }

        [TearDown]
        public void TearDown()
        {
            GameEventBus.ClearAllListeners();

            for (int i = createdObjects.Count - 1; i >= 0; i--)
            {
                Object target = createdObjects[i];
                if (target != null)
                {
                    Object.DestroyImmediate(target);
                }
            }

            createdObjects.Clear();
        }

        /// <summary>
        /// AC-1 XP Curve &amp; Zero-Div Guard: evaluates <c>10</c> @ Lv1, <c>121</c> @ Lv10, <c>193</c> @ Lv15,
        /// strictly <c>&gt;= 10</c> across zero/negative boundary inputs.
        /// </summary>
        [Test]
        public void XpCurve_DefaultParameters_Evaluates10AtLv1_121AtLv10_193AtLv15_With10Floor()
        {
            XpDraftService service = CreateService(out _, out _, out _, metaProgressionEnabled: false);

            Assert.AreEqual(10, service.ComputeXpToNextLevel(1));
            Assert.AreEqual(121, service.ComputeXpToNextLevel(10));
            Assert.AreEqual(193, service.ComputeXpToNextLevel(15));
            Assert.GreaterOrEqual(service.ComputeXpToNextLevel(0), 10);
            Assert.GreaterOrEqual(service.ComputeXpToNextLevel(-5), 10);
            Assert.AreEqual(10, XpDraftService.EvaluateXpToNextLevel(1, 0, 0, 0f));
        }

        /// <summary>
        /// AC-2 Build Slot Cap &amp; Non-Duplicate 3-Card Roll: given 4 weapons (2 at Lv3, 2 at Lv1) + 2 passives,
        /// rolling excludes unowned 5th weapons, excludes Lv3 items, returns 3 distinct IDs, and includes &gt;= 1 owned upgrade.
        /// </summary>
        [Test]
        public void RollDraftCards_FourWeaponsEquipped_Returns3DistinctExcludingUnownedWeaponAndPrioritizingOwned()
        {
            XpDraftService service = CreateService(out _, out FakeAutoWeaponService weaponService, out _, metaProgressionEnabled: false);
            weaponService.OwnedWeaponCount = 4;
            weaponService.OwnedPassiveCount = 2;

            // Even if candidate source accidentally includes Lv3 maxed items, unowned 5th weapon, or duplicates, XpDraftService enforces constraints.
            weaponService.Candidates.Add(MakeCard("wpn_lantern", UpgradeSlotCategory.Weapon, 3, 3, isOwned: true));
            weaponService.Candidates.Add(MakeCard("wpn_orb", UpgradeSlotCategory.Weapon, 3, 3, isOwned: true));
            weaponService.Candidates.Add(MakeCard("wpn_dagger", UpgradeSlotCategory.Weapon, 1, 2, isOwned: true));
            weaponService.Candidates.Add(MakeCard("wpn_dagger", UpgradeSlotCategory.Weapon, 1, 2, isOwned: true)); // duplicate
            weaponService.Candidates.Add(MakeCard("wpn_scythe", UpgradeSlotCategory.Weapon, 1, 2, isOwned: true));
            weaponService.Candidates.Add(MakeCard("wpn_new5th", UpgradeSlotCategory.Weapon, 0, 1, isOwned: false)); // forbidden 5th weapon
            weaponService.Candidates.Add(MakeCard("pas_magnet", UpgradeSlotCategory.Passive, 0, 1, isOwned: false));
            weaponService.Candidates.Add(MakeCard("pas_haste", UpgradeSlotCategory.Passive, 0, 1, isOwned: false));

            for (int seed = 1; seed <= 12; seed++)
            {
                IReadOnlyList<DraftCardDefinition> roll = service.RollDraftCards(seed);
                Assert.AreEqual(3, roll.Count);

                var seenIds = new HashSet<string>();
                int ownedCount = 0;

                for (int i = 0; i < roll.Count; i++)
                {
                    DraftCardDefinition card = roll[i];
                    Assert.IsTrue(seenIds.Add(card.CardId), $"Duplicate card ID '{card.CardId}' in seed {seed}.");
                    Assert.AreNotEqual("wpn_new5th", card.CardId, "5th unowned weapon must be excluded at 4/4 weapons.");
                    Assert.LessOrEqual(card.CurrentLevel, 2, "Lv3 maxed card must be excluded.");

                    if (card.IsOwned)
                    {
                        ownedCount++;
                    }
                }

                Assert.GreaterOrEqual(ownedCount, 1, $"Seed {seed} must prioritize >= 1 owned upgrade card.");
            }
        }

        /// <summary>
        /// AC-3 Full Build Fallback Cards (Zero Soft-Lock): with 4 Lv3 weapons + 4 Lv3 passives (0 regular left),
        /// presents 2 MVP Fallback cards executing Heal 20 HP and +8% Run Damage bonus.
        /// </summary>
        [Test]
        public void RollDraftCards_FullBuild4Plus4AtLv3_Offers2MvpFallbackCardsAndExecutesActions()
        {
            XpDraftService service = CreateService(
                out HealthDamageService healthService,
                out FakeAutoWeaponService weaponService,
                out _,
                metaProgressionEnabled: false);

            healthService.Configure(targetMaxHp: 100, initialHp: 60);
            weaponService.OwnedWeaponCount = 4;
            weaponService.OwnedPassiveCount = 4;
            // All candidates either maxed at Lv3 or unowned 5th slots -> 0 eligible regular cards.
            weaponService.Candidates.Add(MakeCard("wpn_lantern", UpgradeSlotCategory.Weapon, 3, 3, isOwned: true));
            weaponService.Candidates.Add(MakeCard("pas_magnet", UpgradeSlotCategory.Passive, 3, 3, isOwned: true));
            weaponService.Candidates.Add(MakeCard("pas_new5th", UpgradeSlotCategory.Passive, 0, 1, isOwned: false));

            IReadOnlyList<DraftCardDefinition> roll = service.RollDraftCards();
            Assert.AreEqual(2, roll.Count, "MVP Fallback must show 2 clean cards when MetaProgressionEnabled is false.");
            Assert.AreEqual(DraftCardKind.FallbackHeal, roll[0].Kind);
            Assert.AreEqual(DraftCardKind.FallbackDamage, roll[1].Kind);

            service.ApplyDraftChoice(roll[0]);
            Assert.AreEqual(80, healthService.CurrentHp, "Heal 20 Fallback card must restore 20 HP via HealthDamageService.");

            service.ApplyDraftChoice(roll[1]);
            Assert.AreEqual(0.08f, weaponService.FallbackDamageBonus, 0.0001f);
            Assert.AreEqual(0.08f, service.FallbackDamageBonus, 0.0001f);
        }

        /// <summary>
        /// AC-3 Alpha Meta Flag Gating: verifies <c>+15 Essence</c> appears iff
        /// <see cref="RunFeatureFlags.MetaProgressionEnabled"/> is <c>true</c>.
        /// </summary>
        [Test]
        public void RollDraftCards_FullBuild_IncludesEssenceCardOnlyWhenMetaProgressionEnabled()
        {
            XpDraftService service = CreateService(
                out _,
                out FakeAutoWeaponService weaponService,
                out _,
                metaProgressionEnabled: true);

            weaponService.OwnedWeaponCount = 4;
            weaponService.OwnedPassiveCount = 4;

            IReadOnlyList<DraftCardDefinition> roll = service.RollDraftCards();
            Assert.AreEqual(3, roll.Count);
            Assert.AreEqual(DraftCardKind.FallbackHeal, roll[0].Kind);
            Assert.AreEqual(DraftCardKind.FallbackDamage, roll[1].Kind);
            Assert.AreEqual(DraftCardKind.FallbackEssence, roll[2].Kind);

            service.ApplyDraftChoice(roll[2]);
            Assert.AreEqual(15, service.PendingMetaEssence);
        }

        /// <summary>
        /// Fallback Damage Cap &amp; Run Reset: verifies <c>fallback_damage_bonus</c> caps strictly at <c>2.0</c>
        /// and clears cleanly back to <c>0</c> on <see cref="RunLifecycleController.ResetRun"/>.
        /// </summary>
        [Test]
        public void ApplyDraftChoice_FallbackDamage_CapsAt200PercentAndClearsOnResetRun()
        {
            XpDraftService service = CreateService(
                out _,
                out FakeAutoWeaponService weaponService,
                out RunLifecycleController lifecycle,
                metaProgressionEnabled: false);

            DraftCardDefinition damageCard = DraftCardDefinition.CreateFallbackDamageBonus8Pct();
            for (int i = 0; i < 40; i++)
            {
                service.ApplyDraftChoice(damageCard);
            }

            Assert.AreEqual(2.0f, weaponService.FallbackDamageBonus, 0.0001f);
            Assert.AreEqual(2.0f, service.FallbackDamageBonus, 0.0001f);

            lifecycle.ResetRun();
            weaponService.ResetRun();
            Assert.AreEqual(0f, service.FallbackDamageBonus, 0.0001f);
            Assert.AreEqual(0f, weaponService.FallbackDamageBonus, 0.0001f);
        }

        /// <summary>
        /// Control Manifest Guardrail: confirms <see cref="RunFeatureFlags"/> uses private serialized fields
        /// with read-only public properties so runtime callers cannot mutate asset configuration.
        /// </summary>
        [Test]
        public void RunFeatureFlags_ExposesReadOnlyPropertiesWithoutPublicSetters()
        {
            RunFeatureFlags flags = RunFeatureFlags.CreateRuntimeInstance(
                bossModeEnabled: true,
                pumpkinGhoulEnabled: false,
                metaProgressionEnabled: true,
                verticalSliceWeaponsEnabled: false);
            createdObjects.Add(flags);

            Assert.IsTrue(flags.IsBossModeEnabled);
            Assert.IsFalse(flags.PumpkinGhoulEnabled);
            Assert.IsTrue(flags.MetaProgressionEnabled);
            Assert.IsFalse(flags.VerticalSliceWeaponsEnabled);

            System.Reflection.PropertyInfo metaProp = typeof(RunFeatureFlags).GetProperty(nameof(RunFeatureFlags.MetaProgressionEnabled));
            Assert.IsNotNull(metaProp);
            Assert.IsFalse(metaProp.CanWrite, "RunFeatureFlags properties must be read-only (ADR-0003).");
        }

        private XpDraftService CreateService(
            out HealthDamageService healthService,
            out FakeAutoWeaponService weaponService,
            out RunLifecycleController lifecycle,
            bool metaProgressionEnabled)
        {
            var poolHost = new GameObject("Pool_DraftEditTest");
            createdObjects.Add(poolHost);
            poolHost.SetActive(false);
            var poolService = poolHost.AddComponent<ObjectPoolService>();
            PoolConfigSO poolConfig = PoolConfigSO.CreateDefaultRuntimeInstance();
            createdObjects.Add(poolConfig);
            poolService.Configure(poolConfig);

            var healthHost = new GameObject("Health_DraftEditTest");
            createdObjects.Add(healthHost);
            healthService = healthHost.AddComponent<HealthDamageService>();
            healthService.Configure(targetMaxHp: 100, initialHp: 100);

            weaponService = new FakeAutoWeaponService();

            RunFeatureFlags flags = RunFeatureFlags.CreateRuntimeInstance(metaProgressionEnabled: metaProgressionEnabled);
            createdObjects.Add(flags);

            XpDraftConfigSO xpConfig = XpDraftConfigSO.CreateRuntimeDefault();
            createdObjects.Add(xpConfig);

            var xpHost = new GameObject("XpDraftService_EditTest");
            createdObjects.Add(xpHost);
            var xpService = xpHost.AddComponent<XpDraftService>();
            xpService.Configure(poolService, null, xpConfig);
            xpService.ConfigureDraftDependencies(healthService, weaponService, flags);

            var lifecycleHost = new GameObject("Lifecycle_DraftEditTest");
            createdObjects.Add(lifecycleHost);
            lifecycle = lifecycleHost.AddComponent<RunLifecycleController>();
            lifecycle.Configure(poolService);
            lifecycle.RegisterResettable(xpService);

            return xpService;
        }

        private static DraftCardDefinition MakeCard(
            string id,
            UpgradeSlotCategory category,
            int currentLevel,
            int nextLevel,
            bool isOwned)
        {
            DraftCardKind kind = category == UpgradeSlotCategory.Weapon
                ? DraftCardKind.WeaponUpgrade
                : DraftCardKind.PassiveUpgrade;

            return new DraftCardDefinition(
                id,
                id,
                id,
                category,
                kind,
                currentLevel,
                nextLevel,
                DraftCardDefinition.DefaultMaxUpgradeLevel,
                isOwned);
        }
    }
}
