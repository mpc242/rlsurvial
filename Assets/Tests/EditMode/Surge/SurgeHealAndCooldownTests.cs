using System.Collections.Generic;
using LastSpark.Core.Health;
using LastSpark.Feature.Surge;
using LastSpark.Foundation.Events;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;
using Object = UnityEngine.Object;

namespace Game.Tests.EditMode.Surge
{
    /// <summary>
    /// EditMode verification suite for Story 5-2 (<c>TR-surge-002</c>, <c>ADR-0006</c>):
    /// <c>TC-5-2-01..03</c> covering Elite/Boss <c>round(maxHp * 0.25)</c> <c>1x</c> per-Surge comeback heal
    /// (allowed above <c>30%</c>), regular-kill <c>+1 HP</c> cap (<c>+10 HP/Surge</c> and strictly
    /// <c>&lt;= floor(maxHp * 0.30)</c>) across <c>maxHp</c> <c>[80, 370]</c>, ignoring <c>OnEnemyKilled</c>
    /// before <see cref="SurgeState.Active"/> or in <see cref="SurgeState.Ready"/> /
    /// <see cref="SurgeState.Cooldown"/> / <see cref="SurgeState.Locked"/>, counter resets on reactivation
    /// and <see cref="LastBreathSurgeController.OnRunReset"/>, <c>effective_surge_cooldown</c> scaling and
    /// <c>12.0s</c> floor clamp, and zero GC allocation on the kill-event path.
    /// </summary>
    public sealed class SurgeHealAndCooldownTests
    {
        private readonly List<Object> createdObjects = new List<Object>();
        private readonly List<SurgeStateChangedEvent> observedStateEvents = new List<SurgeStateChangedEvent>(8);

        [SetUp]
        public void SetUp()
        {
            GameEventBus.ResetStaticState();
            Time.timeScale = 1f;
            observedStateEvents.Clear();
            GameEventBus.OnSurgeStateChanged += HandleSurgeStateChanged;
        }

        [TearDown]
        public void TearDown()
        {
            GameEventBus.ResetStaticState();
            Time.timeScale = 1f;
            observedStateEvents.Clear();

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
        /// TC-5-2-01: First Elite (<see cref="EnemyType.ElitePumpkinLord"/>) or Boss
        /// (<see cref="EnemyType.LordOfShadows"/>) kill during <see cref="SurgeState.Active"/> at
        /// <c>10/100</c> HP heals <c>round(100 * 0.25) = +25 HP</c> (<c>35/100</c>, above <c>30%</c>),
        /// second Elite/Boss kill in the same Surge grants <c>0 HP</c>, and rounding holds across <c>[80, 370]</c>.
        /// </summary>
        [Test]
        public void EliteAndBossKills_FirstKillInActiveSurge_HealsQuarterMaxHpAbove30PercentAndCapsSecondKill()
        {
            // Arrange (Elite first)
            CreateSurgeHarness(maxHp: 100, initialHp: 10, out HealthDamageService eliteHealth, out LastBreathSurgeController eliteSurge);
            ActivateSurgeViaLowHp(eliteHealth);
            Assert.AreEqual(SurgeState.Active, eliteSurge.CurrentState);
            Assert.AreEqual(0, eliteSurge.EliteHealsUsed);

            // Act: First Elite kill heals +25 (above 30% threshold), second Elite and third Boss heal 0.
            RaiseKill(EnemyType.ElitePumpkinLord);
            int hpAfterFirstElite = eliteHealth.CurrentHp;
            int eliteHealsAfterFirst = eliteSurge.EliteHealsUsed;

            RaiseKill(EnemyType.ElitePumpkinLord);
            RaiseKill(EnemyType.LordOfShadows);

            // Assert
            Assert.AreEqual(35, hpAfterFirstElite);
            Assert.AreEqual(1, eliteHealsAfterFirst);
            Assert.AreEqual(35, eliteHealth.CurrentHp);
            Assert.AreEqual(1, eliteSurge.EliteHealsUsed);
            Assert.IsTrue(eliteSurge.IsSurgeActive, "Healing above 30% must not cancel active Surge overload.");

            // Arrange (Boss first in a separate controller)
            CreateSurgeHarness(maxHp: 100, initialHp: 10, out HealthDamageService bossHealth, out LastBreathSurgeController bossSurge);
            ActivateSurgeViaLowHp(bossHealth);

            // Act: First Boss kill heals +25; subsequent Elite kill grants 0.
            RaiseKill(EnemyType.LordOfShadows);
            int hpAfterBoss = bossHealth.CurrentHp;
            RaiseKill(EnemyType.ElitePumpkinLord);

            // Assert
            Assert.AreEqual(35, hpAfterBoss);
            Assert.AreEqual(35, bossHealth.CurrentHp);
            Assert.AreEqual(1, bossSurge.EliteHealsUsed);

            // Assert round(maxHp * 0.25) across [80, 370] boundaries (Mathf.RoundToInt)
            AssertEliteHealForMaxHp(maxHp: 80, initialHp: 10, expectedHeal: 20);
            AssertEliteHealForMaxHp(maxHp: 120, initialHp: 10, expectedHeal: 30);
            AssertEliteHealForMaxHp(maxHp: 370, initialHp: 10, expectedHeal: Mathf.RoundToInt(370 * 0.25f));
        }

        /// <summary>
        /// TC-5-2-02: Regular kills during <see cref="SurgeState.Active"/> at <c>10/100</c> HP heal
        /// <c>+1 HP</c> each for the first <c>10</c> kills (<c>10 -&gt; 20/100</c>) and <c>0 HP</c> for kills <c>11..15</c>.
        /// </summary>
        [Test]
        public void RegularKills_ActiveSurgeAt10Of100_Heals10KillsThenZeroForKills11To15()
        {
            // Arrange
            CreateSurgeHarness(maxHp: 100, initialHp: 10, out HealthDamageService health, out LastBreathSurgeController surge);
            ActivateSurgeViaLowHp(health);
            Assert.AreEqual(SurgeState.Active, surge.CurrentState);

            // Act: 10 regular kills across all regular archetypes -> +10 HP
            EnemyType[] regularTypes = { EnemyType.Bat, EnemyType.Skeleton, EnemyType.PumpkinGhoul };
            for (int i = 0; i < 10; i++)
            {
                RaiseKill(regularTypes[i % regularTypes.Length]);
            }

            int hpAfterTen = health.CurrentHp;
            int usedAfterTen = surge.RegularHealsUsed;

            // Act: Kills 11..15 -> 0 HP
            for (int i = 0; i < 5; i++)
            {
                RaiseKill(regularTypes[i % regularTypes.Length]);
            }

            // Assert
            Assert.AreEqual(20, hpAfterTen);
            Assert.AreEqual(10, usedAfterTen);
            Assert.AreEqual(20, health.CurrentHp);
            Assert.AreEqual(10, surge.RegularHealsUsed);
        }

        /// <summary>
        /// TC-5-2-02: Regular Surge kills route through <c>ApplyHeal(1, allowAboveLowHpThreshold: false)</c>,
        /// never healing past <c>floor(maxHp * 0.30)</c> across <c>[80, 370]</c> or when HP is already
        /// above <c>30%</c> following an Elite comeback heal.
        /// </summary>
        [Test]
        public void RegularKills_LowHpThresholdCapAcross80To370AndAfterEliteHeal_NeverHealsAboveFloor30Percent()
        {
            // Arrange: 25/100 can only heal +5 up to floor(100 * 0.30) = 30
            CreateSurgeHarness(maxHp: 100, initialHp: 25, out HealthDamageService nearThresholdHealth, out LastBreathSurgeController nearThresholdSurge);
            ActivateSurgeViaLowHp(nearThresholdHealth);

            // Act
            for (int i = 0; i < 10; i++)
            {
                RaiseKill(EnemyType.Bat);
            }

            // Assert
            Assert.AreEqual(30, nearThresholdHealth.CurrentHp);
            Assert.AreEqual(5, nearThresholdSurge.RegularHealsUsed);

            // Arrange: Elite heal lifts 10/100 -> 35/100 (> 30%); regular kills afterwards must heal 0 HP
            CreateSurgeHarness(maxHp: 100, initialHp: 10, out HealthDamageService postEliteHealth, out LastBreathSurgeController postEliteSurge);
            ActivateSurgeViaLowHp(postEliteHealth);
            RaiseKill(EnemyType.ElitePumpkinLord);
            Assert.AreEqual(35, postEliteHealth.CurrentHp);

            // Act
            for (int i = 0; i < 5; i++)
            {
                RaiseKill(EnemyType.Skeleton);
            }

            // Assert
            Assert.AreEqual(35, postEliteHealth.CurrentHp);
            Assert.AreEqual(0, postEliteSurge.RegularHealsUsed);

            // Assert floor(maxHp * 0.30) across [80, 370]
            int[] sampleMaxHps = { 80, 90, 103, 185, 370 };
            for (int i = 0; i < sampleMaxHps.Length; i++)
            {
                int maxHp = sampleMaxHps[i];
                int expectedFloor = Mathf.FloorToInt(maxHp * 0.30f);
                int startHp = expectedFloor - 3;

                CreateSurgeHarness(maxHp, startHp, out HealthDamageService sampleHealth, out LastBreathSurgeController sampleSurge);
                ActivateSurgeViaLowHp(sampleHealth);

                for (int k = 0; k < 10; k++)
                {
                    RaiseKill(EnemyType.PumpkinGhoul);
                }

                Assert.AreEqual(expectedFloor, sampleHealth.CurrentHp, $"Regular kills must cap at floor({maxHp} * 0.30) = {expectedFloor}.");
                Assert.AreEqual(3, sampleSurge.RegularHealsUsed);
            }
        }

        /// <summary>
        /// TC-5-2-03 &amp; Implementation Note 2: <c>OnEnemyKilled</c> events fired before Surge transitions
        /// to <see cref="SurgeState.Active"/> in the same frame, or while <see cref="SurgeState.Ready"/>,
        /// <see cref="SurgeState.Cooldown"/>, or <see cref="SurgeState.Locked"/>, are ignored cleanly.
        /// </summary>
        [Test]
        public void EnemyKilledEvents_BeforeActiveOrInReadyCooldownLocked_AreIgnoredWithoutHealing()
        {
            // Arrange: Ready at 10/100 HP
            CreateSurgeHarness(maxHp: 100, initialHp: 10, out HealthDamageService health, out LastBreathSurgeController surge);
            Assert.AreEqual(SurgeState.Ready, surge.CurrentState);

            // Act 1: Same-frame kills BEFORE activation in Ready state must grant 0 HP
            RaiseKill(EnemyType.ElitePumpkinLord);
            RaiseKill(EnemyType.Bat);
            Assert.AreEqual(10, health.CurrentHp);
            Assert.AreEqual(0, surge.EliteHealsUsed);
            Assert.AreEqual(0, surge.RegularHealsUsed);

            // Act 2: Activate Surge later in the same frame -> subsequent kill heals normally
            ActivateSurgeViaLowHp(health);
            Assert.AreEqual(SurgeState.Active, surge.CurrentState);
            RaiseKill(EnemyType.Bat);
            Assert.AreEqual(11, health.CurrentHp);
            Assert.AreEqual(1, surge.RegularHealsUsed);

            // Act 3: Advance 5.0s into Cooldown -> kills grant 0 HP
            StepSurge(surge, 5.0f);
            Assert.AreEqual(SurgeState.Cooldown, surge.CurrentState);
            RaiseKill(EnemyType.ElitePumpkinLord);
            RaiseKill(EnemyType.Skeleton);
            Assert.AreEqual(11, health.CurrentHp);

            // Act 4: Transition to Locked via OnPlayerDied -> kills grant 0 HP
            GameEventBus.RaisePlayerDied(0, 100);
            Assert.AreEqual(SurgeState.Locked, surge.CurrentState);
            RaiseKill(EnemyType.LordOfShadows);
            RaiseKill(EnemyType.PumpkinGhoul);
            Assert.AreEqual(11, health.CurrentHp);
        }

        /// <summary>
        /// Implementation Note 1: Verifies <see cref="LastBreathSurgeController.EliteHealsUsed"/> and
        /// <see cref="LastBreathSurgeController.RegularHealsUsed"/> reset cleanly on every new Surge
        /// activation and on <see cref="LastBreathSurgeController.OnRunReset"/>.
        /// </summary>
        [Test]
        public void HealCounters_OnNextSurgeActivationAndOnRunReset_ResetCleanly()
        {
            // Arrange: Use 10 regular heals + 1 Elite heal in Surge 1
            CreateSurgeHarness(maxHp: 100, initialHp: 10, out HealthDamageService health, out LastBreathSurgeController surge);
            ActivateSurgeViaLowHp(health);

            for (int i = 0; i < 10; i++)
            {
                RaiseKill(EnemyType.Bat);
            }

            RaiseKill(EnemyType.ElitePumpkinLord);
            Assert.AreEqual(45, health.CurrentHp);
            Assert.AreEqual(10, surge.RegularHealsUsed);
            Assert.AreEqual(1, surge.EliteHealsUsed);

            // Complete Surge 1 (5.0s) and default Cooldown (25.0s) -> Ready (stepping health shield timer too)
            StepSimulation(surge, health, 5.0f);
            Assert.AreEqual(SurgeState.Cooldown, surge.CurrentState);
            StepSimulation(surge, health, 25.0f);
            Assert.AreEqual(SurgeState.Ready, surge.CurrentState);
            Assert.IsFalse(health.IsInvulnerable);

            // Drop HP back below 30% (45 - 25 -> 20/100) to trigger Surge 2 cleanly
            health.ApplyPlayerHit(25);
            Assert.AreEqual(20, health.CurrentHp);
            Assert.AreEqual(SurgeState.Active, surge.CurrentState);
            Assert.AreEqual(0, surge.EliteHealsUsed);
            Assert.AreEqual(0, surge.RegularHealsUsed);

            // Act: Fresh budgets work in Surge 2
            RaiseKill(EnemyType.Skeleton);
            RaiseKill(EnemyType.LordOfShadows);
            Assert.AreEqual(1, surge.RegularHealsUsed);
            Assert.AreEqual(1, surge.EliteHealsUsed);
            Assert.AreEqual(46, health.CurrentHp);

            // Act: OnRunReset clears active state and counters immediately
            surge.OnRunReset();
            Assert.AreEqual(SurgeState.Ready, surge.CurrentState);
            Assert.AreEqual(0, surge.EliteHealsUsed);
            Assert.AreEqual(0, surge.RegularHealsUsed);
            Assert.AreEqual(0f, surge.OverloadRemainingTimer, 0.0001f);
            Assert.AreEqual(0f, surge.CooldownRemainingTimer, 0.0001f);
        }

        /// <summary>
        /// TC-5-2-03: Verifies <c>effective_surge_cooldown = max(12.0f, base_surge_cooldown * (1 - meta_surge_cd_reduction))</c>
        /// defaults to <c>25.0s</c>, scales cleanly at <c>0.2</c> (<c>20.0s</c>), clamps extreme <c>0.8</c>
        /// reduction at the <c>12.0s</c> floor, sanitizes invalid inputs without mutating <see cref="SurgeConfigSO"/>,
        /// and blocks re-trigger while in <see cref="SurgeState.Cooldown"/>.
        /// </summary>
        [Test]
        public void EffectiveCooldown_DefaultScalingAnd12SecondFloorClamp_BlocksRetriggerWhileInCooldown()
        {
            // Arrange
            SurgeConfigSO configAsset = SurgeConfigSO.CreateRuntimeFallback();
            createdObjects.Add(configAsset);

            CreateSurgeHarness(maxHp: 100, initialHp: 15, out HealthDamageService health, out LastBreathSurgeController surge, configAsset);

            // Assert default 0.0 reduction -> 25.0s
            Assert.AreEqual(0.0f, surge.MetaCooldownReduction, 0.0001f);
            Assert.AreEqual(25.0f, surge.EffectiveCooldownDuration, 0.0001f);

            // Assert 0.2 reduction -> 20.0s and invalid inputs sanitize to 0.0 -> 25.0s
            surge.SetMetaSurgeCooldownReduction(0.2f);
            Assert.AreEqual(20.0f, surge.EffectiveCooldownDuration, 0.0001f);

            surge.SetMetaSurgeCooldownReduction(-0.5f);
            Assert.AreEqual(0.0f, surge.MetaCooldownReduction, 0.0001f);
            Assert.AreEqual(25.0f, surge.EffectiveCooldownDuration, 0.0001f);

            surge.SetMetaSurgeCooldownReduction(float.NaN);
            Assert.AreEqual(0.0f, surge.MetaCooldownReduction, 0.0001f);
            Assert.AreEqual(25.0f, surge.EffectiveCooldownDuration, 0.0001f);

            // Act: Extreme 0.8 reduction -> 25.0 * (1 - 0.8) = 5.0 -> clamped at 12.0s floor
            surge.SetMetaSurgeCooldownReduction(0.8f);
            Assert.AreEqual(0.8f, surge.MetaCooldownReduction, 0.0001f);
            Assert.AreEqual(12.0f, surge.EffectiveCooldownDuration, 0.0001f);
            Assert.AreEqual(0.0f, configAsset.MetaCooldownReduction, 0.0001f, "Runtime override must never mutate SurgeConfigSO.");

            // Trigger Surge and advance 5.0s to enter Cooldown
            observedStateEvents.Clear();
            ActivateSurgeViaLowHp(health);
            StepSurge(surge, 5.0f);

            Assert.AreEqual(SurgeState.Cooldown, surge.CurrentState);
            Assert.AreEqual(12.0f, surge.CooldownRemainingTimer, 0.0001f);
            Assert.AreEqual(2, observedStateEvents.Count);
            Assert.AreEqual(new SurgeStateChangedEvent(SurgeState.Active, SurgeState.Cooldown, 12.0f), observedStateEvents[1]);

            // Step 11.9s (0.1s left in 12.0s Cooldown) and attempt re-trigger at 15% HP -> blocked
            StepSurge(surge, 11.9f);
            Assert.AreEqual(SurgeState.Cooldown, surge.CurrentState);
            Assert.AreEqual(0.1f, surge.CooldownRemainingTimer, 0.005f);

            GameEventBus.RaiseIncomingHitWhileLowHp(new IncomingHitWhileLowHpEvent(10, 15, 100, false));
            GameEventBus.RaiseLowHpThresholdReached(new LowHpThresholdReachedEvent(15, 100));
            Assert.AreEqual(SurgeState.Cooldown, surge.CurrentState);
            Assert.IsFalse(surge.IsSurgeActive);

            // Step remaining 0.1s -> transitions to Ready, then pre-mitigation hit triggers Surge cleanly
            StepSurge(surge, 0.1f);
            Assert.AreEqual(SurgeState.Ready, surge.CurrentState);
            GameEventBus.RaiseIncomingHitWhileLowHp(new IncomingHitWhileLowHpEvent(10, 15, 100, false));
            Assert.AreEqual(SurgeState.Active, surge.CurrentState);
        }

        /// <summary>
        /// Performance Guardrail: Verifies <see cref="GameEventBus.RaiseEnemyKilled"/> processed by
        /// <see cref="LastBreathSurgeController"/> allocates <c>0 B</c> of GC memory during Active Surge.
        /// </summary>
        [Test]
        public void OnEnemyKilled_ActiveSurgeKillPath_AllocatesZeroGcBytes()
        {
            // Arrange
            CreateSurgeHarness(maxHp: 100, initialHp: 10, out HealthDamageService health, out LastBreathSurgeController surge);
            ActivateSurgeViaLowHp(health);

            // Warmup JIT & delegate path before GC measurement
            RaiseKill(EnemyType.Bat);
            RaiseKill(EnemyType.ElitePumpkinLord);
            surge.OnRunReset();
            health.Configure(targetMaxHp: 100, initialHp: 10);
            ActivateSurgeViaLowHp(health);

            // Act & Assert: 0 B GC allocation across regular + Elite kills
            Assert.That(() =>
            {
                RaiseKill(EnemyType.Bat);
                RaiseKill(EnemyType.Skeleton);
                RaiseKill(EnemyType.ElitePumpkinLord);
                RaiseKill(EnemyType.LordOfShadows);
            }, Is.Not.AllocatingGCMemory());
        }

        private void AssertEliteHealForMaxHp(int maxHp, int initialHp, int expectedHeal)
        {
            CreateSurgeHarness(maxHp, initialHp, out HealthDamageService health, out LastBreathSurgeController surge);
            ActivateSurgeViaLowHp(health);

            RaiseKill(EnemyType.ElitePumpkinLord);

            Assert.AreEqual(initialHp + expectedHeal, health.CurrentHp, $"Elite kill at {initialHp}/{maxHp} must heal +{expectedHeal}.");
            Assert.AreEqual(1, surge.EliteHealsUsed);
        }

        private void CreateSurgeHarness(
            int maxHp,
            int initialHp,
            out HealthDamageService health,
            out LastBreathSurgeController surge,
            SurgeConfigSO configOverride = null)
        {
            GameObject host = new GameObject("SurgeEditModeHarness");
            createdObjects.Add(host);

            health = host.AddComponent<HealthDamageService>();
            health.Configure(targetMaxHp: maxHp, initialHp: initialHp);

            surge = host.AddComponent<LastBreathSurgeController>();
            surge.Configure(targetHealthService: health, targetConfig: configOverride);
        }

        private static void ActivateSurgeViaLowHp(HealthDamageService health)
        {
            GameEventBus.RaiseLowHpThresholdReached(new LowHpThresholdReachedEvent(health.CurrentHp, health.MaxHp));
        }

        private static void RaiseKill(EnemyType enemyType)
        {
            GameEventBus.RaiseEnemyKilled(new EnemyKilledEvent(enemyType, Vector2.zero, 1));
        }

        private static void StepSurge(LastBreathSurgeController surge, float totalSeconds)
        {
            StepSimulation(surge, null, totalSeconds);
        }

        private static void StepSimulation(LastBreathSurgeController surge, HealthDamageService health, float totalSeconds)
        {
            const float step = 0.05f;
            int fullSteps = Mathf.FloorToInt(totalSeconds / step);
            for (int i = 0; i < fullSteps; i++)
            {
                if (health != null)
                {
                    health.TickTimers(step);
                }

                surge.TickSurge(step);
            }

            float remainder = totalSeconds - (fullSteps * step);
            if (remainder > 0.0001f)
            {
                if (health != null)
                {
                    health.TickTimers(remainder);
                }

                surge.TickSurge(remainder);
            }
        }

        private void HandleSurgeStateChanged(SurgeStateChangedEvent evt)
        {
            observedStateEvents.Add(evt);
        }
    }
}
