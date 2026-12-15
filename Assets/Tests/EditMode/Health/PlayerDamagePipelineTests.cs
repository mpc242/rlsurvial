using System.Collections.Generic;
using System.Reflection;
using LastSpark.Core.Health;
using LastSpark.Core.Lifecycle;
using LastSpark.Foundation.Events;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;
using Object = UnityEngine.Object;

namespace Game.Tests.EditMode.Health
{
    /// <summary>
    /// EditMode verification suite for Story 3-1 (<c>TR-health-001</c>, <c>ADR-0006</c>):
    /// ordered player damage intake pipeline, <c>25%</c> normal/Elite and <c>40%</c> telegraphed Boss
    /// Anti-One-Shot caps, flat armor <c>min 1</c> floor, shield-before-HP absorption,
    /// pre-mitigation <see cref="GameEventBus.OnIncomingHitWhileLowHp"/> Surge save,
    /// non-truncating <see cref="HealthDamageService.ActivatePostDraftGrace"/>, lifecycle reset,
    /// and zero-GC allocations during damage intake.
    /// </summary>
    public sealed class PlayerDamagePipelineTests
    {
        private readonly List<Object> createdObjects = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            GameEventBus.ResetStaticState();

            for (int i = createdObjects.Count - 1; i >= 0; i--)
            {
                if (createdObjects[i] != null)
                {
                    Object.DestroyImmediate(createdObjects[i]);
                }
            }

            createdObjects.Clear();
        }

        /// <summary>
        /// AC-1: Verifies that taking 90 normal/Elite damage at 32/100 HP caps at 25 (25% MaxHP),
        /// lowers HP to 7, emits <see cref="GameEventBus.OnLowHpThresholdReached"/>, and does NOT kill the player.
        /// </summary>
        [Test]
        public void ApplyPlayerHit_NormalHit90At32Hp_CapsAt25Leaves7HpAndEmitsLowHpWithoutDeath()
        {
            // Arrange
            HealthDamageService service = CreateService(maxHp: 100, initialHp: 32, flatArmor: 0, initialShield: 0);
            int lowHpCalls = 0;
            int lastLowHpCurrent = -1;
            int diedCalls = 0;
            PlayerDamagedEvent lastDamaged = default;
            int damagedCalls = 0;

            GameEventBus.OnLowHpThresholdReached += evt =>
            {
                lowHpCalls++;
                lastLowHpCurrent = evt.CurrentHp;
            };
            GameEventBus.OnPlayerDied += () => diedCalls++;
            GameEventBus.OnPlayerDamaged += evt =>
            {
                damagedCalls++;
                lastDamaged = evt;
            };

            // Act
            bool applied = service.ApplyPlayerHit(90, isTelegraphedBossHit: false);

            // Assert
            Assert.IsTrue(applied);
            Assert.AreEqual(7, service.CurrentHp);
            Assert.IsTrue(service.IsLowHp);
            Assert.IsFalse(service.IsDead);
            Assert.AreEqual(1, lowHpCalls);
            Assert.AreEqual(7, lastLowHpCurrent);
            Assert.AreEqual(0, diedCalls);
            Assert.AreEqual(1, damagedCalls);
            Assert.AreEqual(25, lastDamaged.AppliedHpDamage);
            Assert.AreEqual(0, lastDamaged.ShieldAbsorbed);
            Assert.AreEqual(7, lastDamaged.CurrentHp);
            Assert.AreEqual(HealthDamageService.DefaultIFrameDuration, service.InvulnTimer, 0.0001f);
        }

        /// <summary>
        /// AC-1 Edge Case: Verifies that taking 90 normal damage at 26/100 HP (when Surge does not shield)
        /// caps at 25 and leaves 1 HP (&gt; 0) without entering Dead.
        /// </summary>
        [Test]
        public void ApplyPlayerHit_NormalHit90At26Hp_CapsAt25Leaves1HpAlive()
        {
            // Arrange
            HealthDamageService service = CreateService(maxHp: 100, initialHp: 26, flatArmor: 0, initialShield: 0);
            int diedCalls = 0;
            int lowHpCalls = 0;
            GameEventBus.OnPlayerDied += () => diedCalls++;
            GameEventBus.OnLowHpThresholdReached += _ => lowHpCalls++;

            // Act
            bool applied = service.ApplyPlayerHit(90, isTelegraphedBossHit: false);

            // Assert
            Assert.IsTrue(applied);
            Assert.AreEqual(1, service.CurrentHp);
            Assert.IsFalse(service.IsDead);
            Assert.AreEqual(0, diedCalls);
            Assert.AreEqual(1, lowHpCalls);
        }

        /// <summary>
        /// AC-2: Verifies that a telegraphed Boss [!] hit of 60 damage at 100 MaxHP caps at 40 (40% MaxHP).
        /// </summary>
        [Test]
        public void ApplyPlayerHit_TelegraphedBossHit60At100Hp_CapsAt40Leaves60Hp()
        {
            // Arrange
            HealthDamageService service = CreateService(maxHp: 100, initialHp: 100, flatArmor: 0, initialShield: 0);
            PlayerDamagedEvent lastDamaged = default;
            GameEventBus.OnPlayerDamaged += evt => lastDamaged = evt;

            // Act
            bool applied = service.ApplyPlayerHit(60, isTelegraphedBossHit: true);

            // Assert
            Assert.IsTrue(applied);
            Assert.AreEqual(60, service.CurrentHp);
            Assert.AreEqual(40, lastDamaged.AppliedHpDamage);
            Assert.IsTrue(lastDamaged.IsTelegraphedBossHit);
        }

        /// <summary>
        /// AC-2: Verifies that 5 incoming damage against 20 flat armor still applies the minimum floor of 1 HP damage.
        /// </summary>
        [Test]
        public void ApplyPlayerHit_Incoming5WithArmor20_AppliesMinimumFloor1Damage()
        {
            // Arrange
            HealthDamageService service = CreateService(maxHp: 100, initialHp: 100, flatArmor: 20, initialShield: 0);

            // Act
            bool applied = service.ApplyPlayerHit(5, isTelegraphedBossHit: false);

            // Assert
            Assert.IsTrue(applied);
            Assert.AreEqual(99, service.CurrentHp);
        }

        /// <summary>
        /// AC-2 Edge Case: Verifies that active shield absorbs capped damage before any HP deduction occurs
        /// and emits <see cref="GameEventBus.OnShieldChanged"/> and <see cref="GameEventBus.OnHpChanged"/> accurately.
        /// </summary>
        [Test]
        public void ApplyPlayerHit_ActiveShield15AgainstCapped25Hit_Absorbs15AndDeducts10Hp()
        {
            // Arrange
            HealthDamageService service = CreateService(maxHp: 100, initialHp: 100, flatArmor: 0, initialShield: 15);
            ShieldChangedEvent lastShield = default;
            int shieldCalls = 0;
            PlayerDamagedEvent lastDamaged = default;

            GameEventBus.OnShieldChanged += evt =>
            {
                shieldCalls++;
                lastShield = evt;
            };
            GameEventBus.OnPlayerDamaged += evt => lastDamaged = evt;

            // Act
            bool applied = service.ApplyPlayerHit(90, isTelegraphedBossHit: false);

            // Assert
            Assert.IsTrue(applied);
            Assert.AreEqual(0, service.ActiveShield);
            Assert.AreEqual(90, service.CurrentHp);
            Assert.AreEqual(1, shieldCalls);
            Assert.IsFalse(lastShield.HasShield);
            Assert.AreEqual(0, lastShield.ActiveShield);
            Assert.AreEqual(15, lastDamaged.ShieldAbsorbed);
            Assert.AreEqual(10, lastDamaged.AppliedHpDamage);
        }

        /// <summary>
        /// AC-3: Verifies that when HP &lt; 30%, <see cref="GameEventBus.OnIncomingHitWhileLowHp"/> fires
        /// BEFORE mitigation/deduction so a ready Surge listener calling <see cref="HealthDamageService.ActivateSurgeShield"/>
        /// blocks the 25 damage hit completely.
        /// </summary>
        [Test]
        public void ApplyPlayerHit_LowHpWithReadySurgeListener_PreMitigationSaveBlocksHitCompletely()
        {
            // Arrange
            HealthDamageService service = CreateService(maxHp: 100, initialHp: 20, flatArmor: 0, initialShield: 0);
            int preMitigationCalls = 0;
            int damagedCalls = 0;

            GameEventBus.OnIncomingHitWhileLowHp += evt =>
            {
                preMitigationCalls++;
                Assert.AreEqual(25, evt.IncomingDamage);
                Assert.AreEqual(20, evt.CurrentHp);
                service.ActivateSurgeShield(HealthDamageService.DefaultSurgeShieldDuration);
            };
            GameEventBus.OnPlayerDamaged += _ => damagedCalls++;

            // Act
            bool applied = service.ApplyPlayerHit(25, isTelegraphedBossHit: false);

            // Assert
            Assert.IsFalse(applied);
            Assert.AreEqual(1, preMitigationCalls);
            Assert.AreEqual(0, damagedCalls);
            Assert.AreEqual(20, service.CurrentHp);
            Assert.IsTrue(service.IsInvulnerable);
            Assert.AreEqual(HealthDamageService.DefaultSurgeShieldDuration, service.SurgeShieldTimer, 0.0001f);
        }

        /// <summary>
        /// AC-3 Edge Case: Verifies that when Surge is on cooldown (listener does not grant shield),
        /// the incoming hit proceeds cleanly and emits <see cref="GameEventBus.OnLowHpThresholdReached"/> when still alive.
        /// </summary>
        [Test]
        public void ApplyPlayerHit_LowHpWithSurgeOnCooldown_AppliesDamageAndEmitsLowHpThreshold()
        {
            // Arrange
            HealthDamageService service = CreateService(maxHp: 100, initialHp: 20, flatArmor: 0, initialShield: 0);
            int preMitigationCalls = 0;
            int lowHpCalls = 0;

            GameEventBus.OnIncomingHitWhileLowHp += _ => preMitigationCalls++;
            GameEventBus.OnLowHpThresholdReached += _ => lowHpCalls++;

            // Act
            bool applied = service.ApplyPlayerHit(10, isTelegraphedBossHit: false);

            // Assert
            Assert.IsTrue(applied);
            Assert.AreEqual(1, preMitigationCalls);
            Assert.AreEqual(10, service.CurrentHp);
            Assert.AreEqual(1, lowHpCalls);
        }

        /// <summary>
        /// AC-3: Verifies that <see cref="HealthDamageService.ActivatePostDraftGrace"/> uses
        /// <c>Mathf.Max(invulnTimer, 0.25f)</c>: preserves a 1.2s timer and raises a 0s timer to 0.25s,
        /// without truncating a 1.5s Surge shield.
        /// </summary>
        [Test]
        public void ActivatePostDraftGrace_PreservesLargerInvulnAndRaisesZeroTimerTo025()
        {
            // Arrange
            HealthDamageService service = CreateService(maxHp: 100, initialHp: 100);

            // Act & Assert 1: 0s -> 0.25s
            service.ActivatePostDraftGrace(0.25f);
            Assert.AreEqual(0.25f, service.InvulnTimer, 0.0001f);

            // Act & Assert 2: 1.2s preserved when 0.25f requested
            service.ActivatePostDraftGrace(1.2f);
            service.ActivatePostDraftGrace(0.25f);
            Assert.AreEqual(1.2f, service.InvulnTimer, 0.0001f);

            // Act & Assert 3: Surge shield 1.5s remains intact
            service.ActivateSurgeShield(1.5f);
            service.ActivatePostDraftGrace(0.25f);
            Assert.AreEqual(1.5f, service.SurgeShieldTimer, 0.0001f);
            Assert.IsTrue(service.IsInvulnerable);
        }

        /// <summary>
        /// Verifies that lethal damage marks <see cref="HealthDamageService.IsDead"/>, emits
        /// <see cref="GameEventBus.OnPlayerDied"/> and <see cref="GameEventBus.OnPlayerDiedDetails"/>
        /// (without <see cref="GameEventBus.OnLowHpThresholdReached"/>), and <see cref="HealthDamageService.OnRunReset"/>
        /// restores full HP, zero shield, zero timers, and alive state.
        /// </summary>
        [Test]
        public void ApplyPlayerHit_LethalHitAndRunReset_EmitsDeathWithoutLowHpThenRestoresCleanState()
        {
            // Arrange
            HealthDamageService service = CreateService(maxHp: 100, initialHp: 10, flatArmor: 0, initialShield: 0);
            int diedCalls = 0;
            PlayerDiedEvent lastDiedDetails = default;
            int lowHpCalls = 0;

            GameEventBus.OnPlayerDied += () => diedCalls++;
            GameEventBus.OnPlayerDiedDetails += evt => lastDiedDetails = evt;
            GameEventBus.OnLowHpThresholdReached += _ => lowHpCalls++;

            // Act: lethal hit
            service.SetFlatArmor(5);
            bool applied = service.ApplyPlayerHit(25, isTelegraphedBossHit: false);

            // Assert death state
            Assert.IsTrue(applied);
            Assert.AreEqual(0, service.CurrentHp);
            Assert.IsTrue(service.IsDead);
            Assert.IsFalse(service.IsLowHp);
            Assert.AreEqual(1, diedCalls);
            Assert.AreEqual(0, lastDiedDetails.FinalHp);
            Assert.AreEqual(100, lastDiedDetails.MaxHp);
            Assert.AreEqual(0, lowHpCalls);
            Assert.IsFalse(service.ApplyPlayerHit(10));

            // Act: reset via IRunLifecycleResettable
            ((IRunLifecycleResettable)service).OnRunReset();

            // Assert clean run reset
            Assert.IsFalse(service.IsDead);
            Assert.AreEqual(100, service.CurrentHp);
            Assert.AreEqual(0, service.ActiveShield);
            Assert.AreEqual(0, service.FlatArmor);
            Assert.AreEqual(0f, service.InvulnTimer, 0.0001f);
            Assert.AreEqual(0f, service.SurgeShieldTimer, 0.0001f);
        }

        /// <summary>
        /// Verifies <see cref="HealthDamageService.TickTimers"/> clamps <c>deltaTime</c> at <c>0.05s</c>
        /// and decrements invulnerability timers safely without negative drift.
        /// </summary>
        [Test]
        public void TickTimers_LargeDeltaTime_ClampsStepTo005Seconds()
        {
            // Arrange
            HealthDamageService service = CreateService(maxHp: 100, initialHp: 100);
            service.ActivatePostDraftGrace(0.25f);
            service.ActivateSurgeShield(1.50f);

            // Act
            service.TickTimers(2.0f);

            // Assert: clamped by MaxDeltaTime (0.05s)
            Assert.AreEqual(0.20f, service.InvulnTimer, 0.0001f);
            Assert.AreEqual(1.45f, service.SurgeShieldTimer, 0.0001f);
        }

        /// <summary>
        /// Control Manifest Guardrail: Verifies steady-state <see cref="HealthDamageService.ApplyPlayerHit"/>
        /// and <see cref="HealthDamageService.TickTimers"/> allocate 0 B on the managed heap across all
        /// damage, shield, HP, and low-HP event paths.
        /// </summary>
        [Test]
        public void ApplyPlayerHit_SteadyStateWithSubscribedListeners_AllocatesZeroBytes()
        {
            // Arrange
            HealthDamageService service = CreateService(maxHp: 100, initialHp: 25, flatArmor: 2, initialShield: 5);
            int totalEventsObserved = 0;

            GameEventBus.OnHpChanged += _ => totalEventsObserved++;
            GameEventBus.OnShieldChanged += _ => totalEventsObserved++;
            GameEventBus.OnPlayerDamaged += _ => totalEventsObserved++;
            GameEventBus.OnLowHpThresholdReached += _ => totalEventsObserved++;
            GameEventBus.OnIncomingHitWhileLowHp += _ => totalEventsObserved++;

            // Warm up JIT/methods across all event paths before measuring GC allocation.
            service.ApplyPlayerHit(15, isTelegraphedBossHit: false);
            service.TickTimers(0.05f);

            service.Configure(targetMaxHp: 100, initialHp: 25, targetFlatArmor: 2, initialShield: 5);
            totalEventsObserved = 0;

            // Act & Assert
            Assert.That(() =>
            {
                service.ApplyPlayerHit(15, isTelegraphedBossHit: false);
                service.TickTimers(0.05f);
            }, Is.Not.AllocatingGCMemory());

            Assert.AreEqual(5, totalEventsObserved);
        }

        /// <summary>
        /// Unity 6.6 Domain Reload Safety: Verifies <see cref="GameEventBus"/> subsystem registration reset
        /// clears all six Story 3-1 health/damage/survival static event delegates.
        /// </summary>
        [Test]
        public void GameEventBus_OnSubsystemRegistration_ClearsAllStory31Events()
        {
            // Arrange
            int calls = 0;
            GameEventBus.OnPlayerDiedDetails += _ => calls++;
            GameEventBus.OnHpChanged += _ => calls++;
            GameEventBus.OnShieldChanged += _ => calls++;
            GameEventBus.OnPlayerDamaged += _ => calls++;
            GameEventBus.OnLowHpThresholdReached += _ => calls++;
            GameEventBus.OnIncomingHitWhileLowHp += _ => calls++;

            MethodInfo resetHook = typeof(GameEventBus).GetMethod(
                "OnSubsystemRegistration",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(resetHook);

            // Act
            resetHook.Invoke(null, null);

            GameEventBus.RaisePlayerDied(0, 100);
            GameEventBus.RaiseHpChanged(new HpChangedEvent(50, 100));
            GameEventBus.RaiseShieldChanged(new ShieldChangedEvent(true, 10));
            GameEventBus.RaisePlayerDamaged(new PlayerDamagedEvent(10, 0, 50, 100, false));
            GameEventBus.RaiseLowHpThresholdReached(new LowHpThresholdReachedEvent(20, 100));
            GameEventBus.RaiseIncomingHitWhileLowHp(new IncomingHitWhileLowHpEvent(25, 20, 100, false));

            // Assert
            Assert.AreEqual(0, calls);
        }

        private HealthDamageService CreateService(
            int maxHp = 100,
            int initialHp = -1,
            int flatArmor = 0,
            int initialShield = 0)
        {
            var host = new GameObject("HealthDamageService_TestHost");
            createdObjects.Add(host);
            var service = host.AddComponent<HealthDamageService>();
            service.Configure(
                targetMaxHp: maxHp,
                initialHp: initialHp,
                targetFlatArmor: flatArmor,
                initialShield: initialShield);
            return service;
        }
    }
}
