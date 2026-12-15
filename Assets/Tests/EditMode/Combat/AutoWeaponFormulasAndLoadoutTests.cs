using System.Collections.Generic;
using System.Reflection;
using LastSpark.Core.Health;
using LastSpark.Core.Lifecycle;
using LastSpark.Core.Progression;
using LastSpark.Feature.Combat;
using LastSpark.Feature.Surge;
using LastSpark.Foundation.Config;
using LastSpark.Foundation.Events;
using LastSpark.Foundation.Pooling;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;
using Object = UnityEngine.Object;

namespace Game.Tests.EditMode.Combat
{
    /// <summary>
    /// EditMode verification suite for Story 6-1 (<c>TR-combat-001</c>, <c>TR-combat-002</c>, <c>ADR-0003</c>, <c>ADR-0006</c>):
    /// covers <c>TC-6-1-01..03</c> (<c>effective_fire_interval</c> &amp; <c>0.18s</c> floor, <c>weapon_base_damage</c>
    /// &amp; <see cref="HealthDamageService.ApplyEnemyDamage"/> integration into <see cref="AutoWeaponManager.GetWeaponDamageBreakdown"/>,
    /// <c>synergy_empowered</c> Lv2+Surge vs Lv3 Awakening, <c>4+4</c> max Lv3 filtering, <see cref="RunFeatureFlags.VerticalSliceWeaponsEnabled"/>,
    /// <c>ApplyFallbackDamageBonus(+0.08f)</c> cap at <c>2.0f</c>, <c>OnRunReset()</c>, zero-GC guarantees, SO immutability,
    /// and Unity 6.6 skipped Domain Reload <c>SubsystemRegistration</c> safety).
    /// </summary>
    public sealed class AutoWeaponFormulasAndLoadoutTests
    {
        private readonly List<Object> createdObjects = new List<Object>();

        [SetUp]
        public void SetUp()
        {
            GameEventBus.ResetStaticState();
            Time.timeScale = 1f;
        }

        [TearDown]
        public void TearDown()
        {
            GameEventBus.ResetStaticState();
            Time.timeScale = 1f;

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
        /// TC-6-1-01 (AC-1): Evaluates <c>effective_fire_interval = 0.375s</c> for Lantern Bolt Lv3
        /// (<c>0.9s</c> base, <c>0.25</c> Lv3 CD reduction) + Ignite Core Lv3 (<c>+0.30</c>) + Surge (<c>+0.50</c>),
        /// clamps extreme values (<c>0.2s</c> base, <c>2.0</c> AS bonus) cleanly to <c>&gt;= 0.18s</c>,
        /// keeps denominator <c>&gt;= 1.0</c> on negative/NaN/Infinity inputs, and validates Pumpkin Orbit <c>&gt;= 0.20s</c> hit-CD.
        /// </summary>
        [Test]
        public void EffectiveFireInterval_LanternBoltLv3IgniteCoreLv3Surge_Evaluates0375sAndClampsExtremeTo018s()
        {
            // Arrange
            AutoWeaponManager manager = CreateCombatHarness(
                verticalSliceEnabled: false,
                out _,
                out _);

            manager.ApplyUpgradeChoice(WeaponConfigSO.LanternBoltId); // Lv2
            manager.ApplyUpgradeChoice(WeaponConfigSO.LanternBoltId); // Lv3
            manager.ApplyUpgradeChoice(PassiveConfigSO.IgniteCoreId); // Lv1
            manager.ApplyUpgradeChoice(PassiveConfigSO.IgniteCoreId); // Lv2
            manager.ApplyUpgradeChoice(PassiveConfigSO.IgniteCoreId); // Lv3 (+0.30 AS)
            manager.SetSurgeState(true, AutoWeaponManager.DefaultSurgeDamageBonus, AutoWeaponManager.DefaultSurgeAttackSpeedBonus);

            // Act
            float interval = manager.GetEffectiveFireInterval(WeaponConfigSO.LanternBoltId);
            float orbitHitCd = manager.GetEffectiveOrbitHitCooldown(WeaponConfigSO.PumpkinOrbitId);

            // Assert standard GDD case: (0.9 * (1 - 0.25)) / (1 + 0.30 + 0.50) = 0.675 / 1.80 = 0.375s
            Assert.AreEqual(0.375f, interval, 0.0001f);
            Assert.AreEqual(0.50f / 1.80f, orbitHitCd, 0.0001f);

            // Act & Assert extreme case: base_cooldown = 0.2s, total bonus = 2.0 => 0.2 / 3.0 = 0.0667s -> clamped 0.18s
            WeaponConfigSO extremeWeapon = WeaponConfigSO.CreateRuntimeFallback(
                id: "extreme_bolt",
                title: "Extreme Bolt",
                cooldown: 0.2f,
                lv1CdReduction: 0f,
                lv2CdReduction: 0.15f,
                lv3CdReduction: 0.25f);
            createdObjects.Add(extremeWeapon);

            float extremeStatic = WeaponConfigSO.ComputeEffectiveFireInterval(
                baseCooldown: 0.2f,
                levelCdReduction: 0f,
                passiveAttackSpeedBonus: 1.5f,
                surgeAttackSpeedBonus: 0.5f);
            float extremeInstance = extremeWeapon.ComputeEffectiveFireInterval(
                level: 1,
                passiveAttackSpeedBonus: 1.5f,
                surgeAttackSpeedBonus: 0.5f);

            Assert.AreEqual(0.18f, extremeStatic, 0.0001f);
            Assert.AreEqual(0.18f, extremeInstance, 0.0001f);
            Assert.GreaterOrEqual(extremeStatic, WeaponConfigSO.MinFireInterval);

            // Edge cases: negative/NaN/Infinity bonuses must never yield denominator < 1.0 or divide-by-zero
            Assert.AreEqual(0.9f, WeaponConfigSO.ComputeEffectiveFireInterval(0.9f, 0f, -2.0f, -1.0f), 0.0001f);
            Assert.AreEqual(0.9f, WeaponConfigSO.ComputeEffectiveFireInterval(0.9f, 0f, float.NaN, float.PositiveInfinity), 0.0001f);
            Assert.AreEqual(WeaponConfigSO.MinFireInterval, WeaponConfigSO.ComputeEffectiveFireInterval(0f, 0f, 0f, 0f), 0.0001f);
            Assert.AreEqual(WeaponConfigSO.MinOrbitHitCooldown, WeaponConfigSO.ComputeEffectiveOrbitHitCooldown(0.50f, 2.0f, 2.0f), 0.0001f);
            Assert.AreEqual(0.50f, WeaponConfigSO.ComputeEffectiveOrbitHitCooldown(0.50f, -5.0f, float.NaN), 0.0001f);
        }

        /// <summary>
        /// TC-6-1-02 (AC-2): Evaluates <c>weapon_base_damage = 30.6</c> for Lantern Bolt Lv3, combines
        /// Ignite Core Lv2 (<c>+24%</c>) and Surge (<c>+50%</c>) through <see cref="HealthDamageService.ApplyEnemyDamage"/>
        /// to inflict <c>53</c> actual damage (<c>round(30.6 * 1.74)</c>), records <c>DamageResult.ActualDamage</c>
        /// in <see cref="AutoWeaponManager.GetWeaponDamageBreakdown"/> with zero GC, and ignores zero/invulnerable hits.
        /// </summary>
        [Test]
        public void WeaponBaseDamage_LanternBoltLv3IgniteLv2Surge_Inflicts53ActualDamageAndRecordsBreakdownZeroGc()
        {
            // Arrange
            AutoWeaponManager manager = CreateCombatHarness(
                verticalSliceEnabled: false,
                out _,
                out _);

            manager.ApplyUpgradeChoice(WeaponConfigSO.LanternBoltId); // Lv2
            manager.ApplyUpgradeChoice(WeaponConfigSO.LanternBoltId); // Lv3 -> 18 * 1.70 = 30.6
            manager.ApplyUpgradeChoice(PassiveConfigSO.IgniteCoreId); // Lv1 (+12%)
            manager.ApplyUpgradeChoice(PassiveConfigSO.IgniteCoreId); // Lv2 (+24%)
            manager.SetSurgeState(true, 0.50f, 0.50f);

            PooledEnemy enemy = CreateActiveEnemy(maxHp: 200f);
            PooledEnemy invulnerableEnemy = CreateActiveEnemy(maxHp: 200f);
            invulnerableEnemy.SetInvulnerable(true);

            // Act
            float baseDamage = manager.GetWeaponBaseDamage(WeaponConfigSO.LanternBoltId);
            DamageResult result = manager.ApplyWeaponDamage(WeaponConfigSO.LanternBoltId, enemy);
            DamageResult ignoredResult = manager.ApplyWeaponDamage(WeaponConfigSO.LanternBoltId, invulnerableEnemy);
            IReadOnlyDictionary<string, int> breakdown = manager.GetWeaponDamageBreakdown();

            // Assert
            Assert.AreEqual(30.6f, baseDamage, 0.0001f);
            Assert.AreEqual(0.24f, manager.PassiveDamageBonus, 0.0001f);
            Assert.AreEqual(0.50f, manager.SurgeDamageBonus, 0.0001f);
            Assert.AreEqual(53, result.ActualDamage);
            Assert.IsFalse(result.Killed);
            Assert.AreEqual(147f, enemy.CurrentHp, 0.001f);
            Assert.AreEqual(DamageResult.Zero, ignoredResult);
            Assert.IsTrue(breakdown.TryGetValue(WeaponConfigSO.LanternBoltId, out int recordedDamage));
            Assert.AreEqual(53, recordedDamage);

            // Zero-GC check on damage recording & breakdown lookup
            DamageResult recordedSample = new DamageResult(53, false);
            TestDelegate recordAction = () =>
            {
                manager.RecordWeaponDamage(WeaponConfigSO.LanternBoltId, recordedSample);
            };
            TestDelegate lookupAction = () =>
            {
                IReadOnlyDictionary<string, int> readOnlyView = manager.GetWeaponDamageBreakdown();
                int _ = readOnlyView[WeaponConfigSO.LanternBoltId];
            };

            // Warm up delegates & JIT paths before GC measurement
            recordAction();
            lookupAction();
            Assert.AreEqual(106, manager.GetWeaponDamageBreakdown()[WeaponConfigSO.LanternBoltId]);

            Assert.That(recordAction, Is.Not.AllocatingGCMemory(), "RecordWeaponDamage must allocate 0 B GC.");
            Assert.That(lookupAction, Is.Not.AllocatingGCMemory(), "GetWeaponDamageBreakdown lookup must allocate 0 B GC.");
        }

        /// <summary>
        /// TC-6-1-03 (AC-3): Verifies <c>synergy_empowered</c> toggles <c>false -&gt; true -&gt; false</c>
        /// for Lantern Bolt Lv2 and Ember Nova Lv2 via <see cref="GameEventBus.OnSurgeStateChanged"/>,
        /// stays <c>false</c> at Lv1 during Surge, and remains <c>true</c> permanently at Lv3.
        /// </summary>
        [Test]
        public void SynergyEmpowered_Lv2WeaponsToggleWithSurgeEventsAndStayTrueAtLv3()
        {
            // Arrange
            AutoWeaponManager manager = CreateCombatHarness(
                verticalSliceEnabled: true,
                out _,
                out _);

            // Lv1 Lantern Bolt must remain false even during Surge
            Assert.AreEqual(1, manager.GetWeaponLevel(WeaponConfigSO.LanternBoltId));
            Assert.IsFalse(manager.IsSynergyEmpowered(WeaponConfigSO.LanternBoltId));

            // Upgrade Lantern Bolt to Lv2 and Ember Nova to Lv2
            manager.ApplyUpgradeChoice(WeaponConfigSO.LanternBoltId); // Lv2
            manager.ApplyUpgradeChoice(WeaponConfigSO.EmberNovaId);   // Lv1
            manager.ApplyUpgradeChoice(WeaponConfigSO.EmberNovaId);   // Lv2

            Assert.IsFalse(manager.IsSynergyEmpowered(WeaponConfigSO.LanternBoltId));
            Assert.IsFalse(manager.IsSynergyEmpowered(WeaponConfigSO.EmberNovaId));

            // Act 1: Surge activates via GameEventBus.OnSurgeStateChanged
            GameEventBus.RaiseSurgeStateChanged(new SurgeStateChangedEvent(SurgeState.Ready, SurgeState.Active, 5.0f));

            Assert.IsTrue(manager.IsSurgeActive);
            Assert.IsTrue(manager.IsSynergyEmpowered(WeaponConfigSO.LanternBoltId));
            Assert.IsTrue(manager.IsSynergyEmpowered(WeaponConfigSO.EmberNovaId));

            // Act 2: Surge expires to Cooldown -> Lv2 weapons revert to false
            GameEventBus.RaiseSurgeStateChanged(new SurgeStateChangedEvent(SurgeState.Active, SurgeState.Cooldown, 25.0f));

            Assert.IsFalse(manager.IsSurgeActive);
            Assert.IsFalse(manager.IsSynergyEmpowered(WeaponConfigSO.LanternBoltId));
            Assert.IsFalse(manager.IsSynergyEmpowered(WeaponConfigSO.EmberNovaId));

            // Act 3: Upgrade both to Lv3 -> synergy_empowered stays true permanently without Surge
            manager.ApplyUpgradeChoice(WeaponConfigSO.LanternBoltId); // Lv3
            manager.ApplyUpgradeChoice(WeaponConfigSO.EmberNovaId);   // Lv3

            Assert.IsTrue(manager.IsSynergyEmpowered(WeaponConfigSO.LanternBoltId));
            Assert.IsTrue(manager.IsSynergyEmpowered(WeaponConfigSO.EmberNovaId));

            // Pure formula check: Lv1 stays false even when Surge is active
            Assert.IsFalse(WeaponConfigSO.EvaluateSynergyEmpowered(weaponLevel: 1, isSurgeActive: true));
            Assert.IsTrue(WeaponConfigSO.EvaluateSynergyEmpowered(weaponLevel: 2, isSurgeActive: true));
            Assert.IsTrue(WeaponConfigSO.EvaluateSynergyEmpowered(weaponLevel: 3, isSurgeActive: false));
        }

        /// <summary>
        /// TC-6-1-03 (AC-3): Enforces <c>RunFeatureFlags.VerticalSliceWeaponsEnabled</c> gating,
        /// strict <c>4+4</c> max-Lv3 slot caps (never offering or equipping a 5th weapon/passive),
        /// zero-GC candidate filtering in <see cref="AutoWeaponManager.GetEligibleUpgrades"/>,
        /// and seamless integration with <see cref="XpDraftService.RollDraftCards"/>.
        /// </summary>
        [Test]
        public void LoadoutFiltering_EnforcesVerticalSliceFlagAnd4Plus4MaxLv3CapWithZeroGc()
        {
            // Part A: VerticalSliceWeaponsEnabled = false excludes Reaper Scythe & Ember Nova
            AutoWeaponManager mvpManager = CreateCombatHarness(
                verticalSliceEnabled: false,
                out _,
                out _);

            IReadOnlyList<DraftCardDefinition> mvpCandidates = mvpManager.GetEligibleUpgrades();
            Assert.IsFalse(ContainsCard(mvpCandidates, WeaponConfigSO.ReaperScytheId));
            Assert.IsFalse(ContainsCard(mvpCandidates, WeaponConfigSO.EmberNovaId));
            Assert.IsTrue(ContainsCard(mvpCandidates, WeaponConfigSO.LanternBoltId));
            Assert.IsTrue(ContainsCard(mvpCandidates, WeaponConfigSO.PumpkinOrbitId));

            mvpManager.ApplyUpgradeChoice(WeaponConfigSO.ReaperScytheId);
            Assert.AreEqual(0, mvpManager.GetWeaponLevel(WeaponConfigSO.ReaperScytheId));
            Assert.AreEqual(1, mvpManager.OwnedWeaponCount);

            // Part B: 5+5 custom catalog with VerticalSliceWeaponsEnabled = true enforces strict 4+4 max Lv3 cap
            var fiveWeapons = new List<WeaponConfigSO>
            {
                WeaponConfigSO.CreateLanternBoltFallback(),
                WeaponConfigSO.CreatePumpkinOrbitFallback(),
                WeaponConfigSO.CreateReaperScytheFallback(),
                WeaponConfigSO.CreateEmberNovaFallback(),
                WeaponConfigSO.CreateRuntimeFallback(id: "extra_fifth_weapon", title: "Fifth Weapon")
            };
            var fivePassives = new List<PassiveConfigSO>
            {
                PassiveConfigSO.CreateQuickstepBootsFallback(),
                PassiveConfigSO.CreateSoulMagnetFallback(),
                PassiveConfigSO.CreateIgniteCoreFallback(),
                PassiveConfigSO.CreateBloodEmberFallback(),
                PassiveConfigSO.CreateRuntimeFallback(id: "extra_fifth_passive", title: "Fifth Passive")
            };
            createdObjects.AddRange(fiveWeapons);
            createdObjects.AddRange(fivePassives);

            AutoWeaponManager fullManager = CreateCombatHarness(
                verticalSliceEnabled: true,
                out _,
                out _,
                customWeapons: fiveWeapons,
                customPassives: fivePassives);

            // Equip 3 more weapons (Lantern Bolt is already Lv1 -> total 4/4 weapons) and 4/4 passives
            fullManager.ApplyUpgradeChoice(WeaponConfigSO.PumpkinOrbitId);
            fullManager.ApplyUpgradeChoice(WeaponConfigSO.ReaperScytheId);
            fullManager.ApplyUpgradeChoice(WeaponConfigSO.EmberNovaId);
            fullManager.ApplyUpgradeChoice(PassiveConfigSO.QuickstepBootsId);
            fullManager.ApplyUpgradeChoice(PassiveConfigSO.SoulMagnetId);
            fullManager.ApplyUpgradeChoice(PassiveConfigSO.IgniteCoreId);
            fullManager.ApplyUpgradeChoice(PassiveConfigSO.BloodEmberId);

            Assert.AreEqual(4, fullManager.OwnedWeaponCount);
            Assert.AreEqual(4, fullManager.OwnedPassiveCount);

            // Zero-GC check on GetEligibleUpgrades()
            fullManager.GetEligibleUpgrades(); // JIT warmup
            IReadOnlyList<DraftCardDefinition> cappedCandidates = null;
            Assert.That(() =>
            {
                cappedCandidates = fullManager.GetEligibleUpgrades();
            }, Is.Not.AllocatingGCMemory());

            Assert.IsFalse(ContainsCard(cappedCandidates, "extra_fifth_weapon"), "5th weapon must not be offered when 4 weapon slots are occupied.");
            Assert.IsFalse(ContainsCard(cappedCandidates, "extra_fifth_passive"), "5th passive must not be offered when 4 passive slots are occupied.");

            fullManager.ApplyUpgradeChoice("extra_fifth_weapon");
            fullManager.ApplyUpgradeChoice("extra_fifth_passive");
            Assert.AreEqual(4, fullManager.OwnedWeaponCount);
            Assert.AreEqual(4, fullManager.OwnedPassiveCount);

            // Level all 4 weapons & 4 passives to Lv3 -> 0 regular upgrades remain -> XpDraftService rolls MVP Fallback cards
            string[] allOwnedIds =
            {
                WeaponConfigSO.LanternBoltId,
                WeaponConfigSO.PumpkinOrbitId,
                WeaponConfigSO.ReaperScytheId,
                WeaponConfigSO.EmberNovaId,
                PassiveConfigSO.QuickstepBootsId,
                PassiveConfigSO.SoulMagnetId,
                PassiveConfigSO.IgniteCoreId,
                PassiveConfigSO.BloodEmberId
            };
            for (int i = 0; i < allOwnedIds.Length; i++)
            {
                fullManager.ApplyUpgradeChoice(allOwnedIds[i]); // Lv2
                fullManager.ApplyUpgradeChoice(allOwnedIds[i]); // Lv3
                fullManager.ApplyUpgradeChoice(allOwnedIds[i]); // Ignored Lv4 attempt
            }

            Assert.AreEqual(3, fullManager.GetWeaponLevel(WeaponConfigSO.LanternBoltId));
            Assert.AreEqual(3, fullManager.GetPassiveLevel(PassiveConfigSO.BloodEmberId));
            Assert.AreEqual(0, fullManager.GetEligibleUpgrades().Count);

            // Verify XpDraftService integration rolls 2 MVP Fallback cards cleanly
            XpDraftService xpService = CreateXpDraftService(fullManager);
            IReadOnlyList<DraftCardDefinition> fallbackRoll = xpService.RollDraftCards(randomSeed: 7);
            Assert.AreEqual(2, fallbackRoll.Count);
            Assert.AreEqual(DraftCardKind.FallbackHeal, fallbackRoll[0].Kind);
            Assert.AreEqual(DraftCardKind.FallbackDamage, fallbackRoll[1].Kind);
        }

        /// <summary>
        /// TC-6-1-03 (AC-3): Caps <c>ApplyFallbackDamageBonus(+0.08f)</c> at <c>2.0f</c>,
        /// clears <c>FallbackDamageBonus = 0f</c>, Surge state, loadout slots, and <see cref="AutoWeaponManager.GetWeaponDamageBreakdown"/>
        /// on <see cref="RunLifecycleController.ResetRun"/>, and preserves isolation across
        /// Unity 6.6 skipped Domain Reload (<see cref="GameEventBus.ResetStaticState"/>).
        /// </summary>
        [Test]
        public void FallbackBonusAndResetRun_CapsAt200PercentAndClearsCleanlyAcrossSubsystemRegistration()
        {
            // Arrange
            AutoWeaponManager manager = CreateCombatHarness(
                verticalSliceEnabled: true,
                out _,
                out RunLifecycleController lifecycle);

            PooledEnemy enemy = CreateActiveEnemy(maxHp: 200f);

            // Apply upgrades, fallback damage bonus beyond 2.0f cap, Surge, and recorded damage
            manager.ApplyUpgradeChoice(WeaponConfigSO.EmberNovaId);
            manager.ApplyUpgradeChoice(PassiveConfigSO.QuickstepBootsId);
            manager.ApplyUpgradeChoice(PassiveConfigSO.SoulMagnetId);
            manager.ApplyUpgradeChoice(PassiveConfigSO.BloodEmberId);
            manager.SetSurgeState(true, 0.50f, 0.50f);
            manager.ApplyWeaponDamage(WeaponConfigSO.LanternBoltId, enemy);

            for (int i = 0; i < 35; i++)
            {
                manager.ApplyFallbackDamageBonus(AutoWeaponManager.FallbackDamageStep);
            }
            manager.ApplyFallbackDamageBonus(-0.50f);
            manager.ApplyFallbackDamageBonus(float.NaN);

            Assert.AreEqual(2.0f, manager.FallbackDamageBonus, 0.0001f);
            Assert.AreEqual(2, manager.OwnedWeaponCount);
            Assert.AreEqual(3, manager.OwnedPassiveCount);
            Assert.Greater(manager.GetWeaponDamageBreakdown()[WeaponConfigSO.LanternBoltId], 0);
            Assert.AreEqual(0.08f, manager.PassiveMoveSpeedBonus, 0.0001f);
            Assert.AreEqual(0.25f, manager.PassiveMagnetBonus, 0.0001f);
            Assert.AreEqual(0.15f, manager.PassiveMaxHpBonus, 0.0001f);
            Assert.AreEqual(2, manager.PassiveFlatArmor);

            // Act: ResetRun via RunLifecycleController (IRunLifecycleResettable)
            lifecycle.ResetRun();

            // Assert clean post-reset state
            Assert.AreEqual(0f, manager.FallbackDamageBonus, 0.0001f);
            Assert.AreEqual(0f, manager.PlayerDamageBonus, 0.0001f);
            Assert.AreEqual(0f, manager.PassiveAttackSpeedBonus, 0.0001f);
            Assert.AreEqual(0f, manager.PassiveMoveSpeedBonus, 0.0001f);
            Assert.AreEqual(0f, manager.PassiveMagnetBonus, 0.0001f);
            Assert.AreEqual(0f, manager.PassiveMaxHpBonus, 0.0001f);
            Assert.AreEqual(0, manager.PassiveFlatArmor);
            Assert.IsFalse(manager.IsSurgeActive);
            Assert.AreEqual(1, manager.OwnedWeaponCount);
            Assert.AreEqual(0, manager.OwnedPassiveCount);
            Assert.AreEqual(1, manager.GetWeaponLevel(WeaponConfigSO.LanternBoltId));
            Assert.AreEqual(0, manager.GetWeaponLevel(WeaponConfigSO.EmberNovaId));
            Assert.AreEqual(0, manager.GetWeaponDamageBreakdown()[WeaponConfigSO.LanternBoltId]);
            Assert.IsFalse(manager.GetWeaponDamageBreakdown().ContainsKey(WeaponConfigSO.EmberNovaId));

            // SubsystemRegistration / skipped Domain Reload isolation check:
            // Simulate static bus reset between Play Mode runs and verify fresh manager has zero leaked state.
            GameEventBus.RaiseSurgeStateChanged(new SurgeStateChangedEvent(SurgeState.Ready, SurgeState.Active, 5.0f));
            Assert.IsTrue(manager.IsSurgeActive);
            GameEventBus.ResetStaticState();

            AutoWeaponManager freshManager = CreateCombatHarness(
                verticalSliceEnabled: false,
                out _,
                out _);

            Assert.AreEqual(0f, freshManager.FallbackDamageBonus, 0.0001f);
            Assert.IsFalse(freshManager.IsSurgeActive);
            Assert.AreEqual(1, freshManager.OwnedWeaponCount);
            Assert.AreEqual(0, freshManager.OwnedPassiveCount);
            Assert.AreEqual(0, freshManager.GetWeaponDamageBreakdown()[WeaponConfigSO.LanternBoltId]);
        }

        /// <summary>
        /// Engine Guardrail (Unity 6.6 skipped Domain Reload): verifies <see cref="WeaponConfigSO"/> and
        /// <see cref="PassiveConfigSO"/> expose strictly read-only properties with no public setters.
        /// </summary>
        [Test]
        public void ScriptableObjectSchemas_WeaponAndPassiveConfigs_HaveNoWritablePublicProperties()
        {
            AssertNoWritableProperties(typeof(WeaponConfigSO));
            AssertNoWritableProperties(typeof(PassiveConfigSO));
        }

        private AutoWeaponManager CreateCombatHarness(
            bool verticalSliceEnabled,
            out HealthDamageService healthService,
            out RunLifecycleController lifecycle,
            IReadOnlyList<WeaponConfigSO> customWeapons = null,
            IReadOnlyList<PassiveConfigSO> customPassives = null)
        {
            var poolHost = new GameObject("Pool_CombatEditTest");
            createdObjects.Add(poolHost);
            poolHost.SetActive(false);
            var poolService = poolHost.AddComponent<ObjectPoolService>();
            PoolConfigSO poolConfig = PoolConfigSO.CreateDefaultRuntimeInstance();
            createdObjects.Add(poolConfig);
            poolService.Configure(poolConfig);

            var lifecycleHost = new GameObject("Lifecycle_CombatEditTest");
            createdObjects.Add(lifecycleHost);
            lifecycle = lifecycleHost.AddComponent<RunLifecycleController>();
            lifecycle.Configure(poolService);

            var healthHost = new GameObject("Health_CombatEditTest");
            createdObjects.Add(healthHost);
            healthService = healthHost.AddComponent<HealthDamageService>();
            healthService.Configure(targetMaxHp: 100, initialHp: 100);
            lifecycle.RegisterResettable(healthService);

            RunFeatureFlags flags = RunFeatureFlags.CreateRuntimeInstance(
                verticalSliceWeaponsEnabled: verticalSliceEnabled);
            createdObjects.Add(flags);

            var combatHost = new GameObject("AutoWeaponManager_CombatEditTest");
            createdObjects.Add(combatHost);
            var manager = combatHost.AddComponent<AutoWeaponManager>();
            manager.Configure(
                targetHealthService: healthService,
                targetFeatureFlags: flags,
                targetSurgeController: null,
                targetLifecycleController: lifecycle,
                targetWeaponConfigs: customWeapons,
                targetPassiveConfigs: customPassives);

            return manager;
        }

        private XpDraftService CreateXpDraftService(AutoWeaponManager weaponManager)
        {
            var poolHost = new GameObject("Pool_XpIntegrationTest");
            createdObjects.Add(poolHost);
            poolHost.SetActive(false);
            var poolService = poolHost.AddComponent<ObjectPoolService>();
            PoolConfigSO poolConfig = PoolConfigSO.CreateDefaultRuntimeInstance();
            createdObjects.Add(poolConfig);
            poolService.Configure(poolConfig);

            var healthHost = new GameObject("Health_XpIntegrationTest");
            createdObjects.Add(healthHost);
            var healthService = healthHost.AddComponent<HealthDamageService>();
            healthService.Configure(targetMaxHp: 100, initialHp: 60);

            RunFeatureFlags flags = RunFeatureFlags.CreateRuntimeInstance(
                metaProgressionEnabled: false,
                verticalSliceWeaponsEnabled: true);
            createdObjects.Add(flags);

            XpDraftConfigSO xpConfig = XpDraftConfigSO.CreateRuntimeDefault();
            createdObjects.Add(xpConfig);

            var xpHost = new GameObject("XpDraftService_IntegrationTest");
            createdObjects.Add(xpHost);
            var xpService = xpHost.AddComponent<XpDraftService>();
            xpService.Configure(poolService, null, xpConfig);
            xpService.ConfigureDraftDependencies(healthService, weaponManager, flags);
            return xpService;
        }

        private PooledEnemy CreateActiveEnemy(float maxHp)
        {
            var enemyHost = new GameObject("TestEnemy_CombatEditTest");
            createdObjects.Add(enemyHost);
            var enemy = enemyHost.AddComponent<PooledEnemy>();

            EnemyConfigSO enemyConfig = EnemyConfigSO.CreateRuntimeInstance(
                EnemyType.Skeleton,
                hp: maxHp,
                speed: 3.0f,
                damage: 15,
                xp: 3,
                priority: false);
            createdObjects.Add(enemyConfig);

            enemy.ApplyConfig(enemyConfig);
            enemy.OnAcquire();
            return enemy;
        }

        private static bool ContainsCard(IReadOnlyList<DraftCardDefinition> cards, string cardId)
        {
            for (int i = 0; i < cards.Count; i++)
            {
                if (string.Equals(cards[i].CardId, cardId, System.StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static void AssertNoWritableProperties(System.Type type)
        {
            PropertyInfo[] properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            for (int i = 0; i < properties.Length; i++)
            {
                Assert.IsFalse(
                    properties[i].CanWrite,
                    $"{type.Name}.{properties[i].Name} must be read-only (ADR-0006 / Unity 6.6 skipped Domain Reload).");
            }
        }
    }
}
