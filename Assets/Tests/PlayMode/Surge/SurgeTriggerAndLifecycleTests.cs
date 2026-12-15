using System.Collections;
using System.Collections.Generic;
using LastSpark.Core.Health;
using LastSpark.Core.Lifecycle;
using LastSpark.Core.Simulation;
using LastSpark.Core.State;
using LastSpark.Feature.Surge;
using LastSpark.Foundation.Events;
using LastSpark.Foundation.Movement;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;
using Object = UnityEngine.Object;

namespace Game.Tests.PlayMode.Surge
{
    /// <summary>
    /// PlayMode integration suite for Story 5-1 (<c>TR-surge-001</c>, <c>ADR-0003</c>, <c>ADR-0006</c>):
    /// <c>TC-5-1-01..03</c> covering auto-trigger below <c>30%</c> MaxHP via <see cref="GameEventBus.OnLowHpThresholdReached"/>
    /// and pre-mitigation <see cref="GameEventBus.OnIncomingHitWhileLowHp"/>, <c>1.5s</c> shield expiry vs
    /// decoupled <c>5.0s</c> overload retention, exact <c>30%</c> &amp; <c>Cooldown</c> blocking,
    /// <c>Time.timeScale = 0</c> Drafting/Pause freeze, <c>OnPlayerDied</c> / <c>ResetRun()</c> cleanup across
    /// skipped Domain Reload, and <c>0 B</c> GC allocation in <see cref="LastBreathSurgeController.TickSurge"/>.
    /// </summary>
    public sealed class SurgeTriggerAndLifecycleTests
    {
        private readonly List<Object> spawnedObjects = new List<Object>();
        private readonly List<SurgeStateChangedEvent> observedStateEvents = new List<SurgeStateChangedEvent>(8);

        [SetUp]
        public void SetUp()
        {
            GameEventBus.ResetStaticState();
            Time.timeScale = 1f;
            observedStateEvents.Clear();
            GameEventBus.OnSurgeStateChanged += HandleSurgeStateChanged;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            GameEventBus.ResetStaticState();
            Time.timeScale = 1f;
            observedStateEvents.Clear();

            for (int i = spawnedObjects.Count - 1; i >= 0; i--)
            {
                Object target = spawnedObjects[i];
                if (target != null)
                {
                    Object.Destroy(target);
                }
            }

            spawnedObjects.Clear();
            yield return null;
        }

        /// <summary>
        /// TC-5-1-01 (Threshold Trigger): Crossing strictly below 30% MaxHP while Ready activates
        /// 1.5s Surge shield and +50% dmg / +50% atk spd / +15% move spd in the same frame.
        /// </summary>
        [UnityTest]
        public IEnumerator OnLowHpThresholdReached_ReadyBelow30Percent_ActivatesSurgeShieldAndOverloadModifiers()
        {
            // Arrange
            CreateHarness(
                maxHp: 100,
                initialHp: 35,
                out HealthDamageService health,
                out PlayerMovement movement,
                out SimulationCoordinator coordinator,
                out _,
                out _,
                out LastBreathSurgeController surge);

            yield return null;
            Assert.AreEqual(SurgeState.Ready, surge.CurrentState);
            Assert.AreEqual(1, coordinator.SurgeTickableCount);

            // Act: 25 damage drops HP 35 -> 10 (< 30%), raising OnLowHpThresholdReached.
            bool applied = health.ApplyPlayerHit(25, isTelegraphedBossHit: false);

            // Assert: Same-frame activation, shield, modifiers, and state event.
            Assert.IsTrue(applied);
            Assert.AreEqual(10, health.CurrentHp);
            Assert.AreEqual(SurgeState.Active, surge.CurrentState);
            Assert.IsTrue(surge.IsSurgeActive);
            Assert.IsTrue(surge.IsShieldActive);
            Assert.AreEqual(1.5f, surge.ShieldRemainingTimer, 0.0001f);
            Assert.AreEqual(5.0f, surge.OverloadRemainingTimer, 0.0001f);
            Assert.AreEqual(1.5f, health.SurgeShieldTimer, 0.0001f);
            Assert.IsTrue(health.IsInvulnerable);
            Assert.AreEqual(0.50f, surge.SurgeDamageBonus, 0.0001f);
            Assert.AreEqual(0.50f, surge.SurgeAttackSpeedBonus, 0.0001f);
            Assert.AreEqual(0.15f, surge.SurgeSpeedBonus, 0.0001f);
            Assert.AreEqual(0.15f, movement.SurgeSpeedBonus, 0.0001f);
            Assert.AreEqual(1, observedStateEvents.Count);
            Assert.AreEqual(new SurgeStateChangedEvent(SurgeState.Ready, SurgeState.Active, 5.0f), observedStateEvents[0]);
        }

        /// <summary>
        /// TC-5-1-01 (Pre-Mitigation Rescue): Taking a hit while already below 30% MaxHP and Ready
        /// triggers Surge on <see cref="GameEventBus.OnIncomingHitWhileLowHp"/> before damage deduction,
        /// blocking the hit cleanly with the 1.5s shield.
        /// </summary>
        [UnityTest]
        public IEnumerator OnIncomingHitWhileLowHp_ReadyBelow30Percent_ActivatesShieldPreMitigationAndBlocksDamage()
        {
            // Arrange
            CreateHarness(
                maxHp: 100,
                initialHp: 20,
                out HealthDamageService health,
                out PlayerMovement movement,
                out _,
                out _,
                out _,
                out LastBreathSurgeController surge);

            yield return null;

            // Act: Incoming 90 hit while already < 30% HP must trigger Surge pre-mitigation and save player.
            bool applied = health.ApplyPlayerHit(90, isTelegraphedBossHit: false);

            // Assert
            Assert.IsFalse(applied);
            Assert.AreEqual(20, health.CurrentHp);
            Assert.IsFalse(health.IsDead);
            Assert.AreEqual(SurgeState.Active, surge.CurrentState);
            Assert.AreEqual(1.5f, health.SurgeShieldTimer, 0.0001f);
            Assert.IsTrue(health.IsInvulnerable);
            Assert.AreEqual(0.50f, surge.SurgeDamageBonus, 0.0001f);
            Assert.AreEqual(0.50f, surge.SurgeAttackSpeedBonus, 0.0001f);
            Assert.AreEqual(0.15f, surge.SurgeSpeedBonus, 0.0001f);
            Assert.AreEqual(0.15f, movement.SurgeSpeedBonus, 0.0001f);
            Assert.AreEqual(1, observedStateEvents.Count);
            Assert.AreEqual(new SurgeStateChangedEvent(SurgeState.Ready, SurgeState.Active, 5.0f), observedStateEvents[0]);
        }

        /// <summary>
        /// TC-5-1-02 (Boundary &amp; Cooldown Guard): Exact 30% MaxHP (30/100 and 27/90) and
        /// <see cref="SurgeState.Cooldown"/> do not trigger Surge or grant shield/buffs.
        /// </summary>
        [UnityTest]
        public IEnumerator LowHpBoundaryAndCooldown_Exact30PercentOrCooldown_DoesNotTriggerSurge()
        {
            // Arrange
            CreateHarness(
                maxHp: 100,
                initialHp: 55,
                out HealthDamageService health,
                out PlayerMovement movement,
                out SimulationCoordinator coordinator,
                out _,
                out _,
                out LastBreathSurgeController surge);

            yield return null;

            // Act 1: 25 hit drops HP 55 -> 30 (exact 30% MaxHP) -> must NOT trigger.
            bool hitTo30 = health.ApplyPlayerHit(25, isTelegraphedBossHit: false);

            // Assert 1
            Assert.IsTrue(hitTo30);
            Assert.AreEqual(30, health.CurrentHp);
            Assert.AreEqual(SurgeState.Ready, surge.CurrentState);
            Assert.AreEqual(0f, health.SurgeShieldTimer, 0.0001f);
            Assert.AreEqual(0f, surge.SurgeDamageBonus, 0.0001f);
            Assert.AreEqual(0, observedStateEvents.Count);

            // Also verify non-100 MaxHP exact 30% boundary (27 / 90) does not trigger via direct events.
            GameEventBus.RaiseLowHpThresholdReached(new LowHpThresholdReachedEvent(27, 90));
            GameEventBus.RaiseIncomingHitWhileLowHp(new IncomingHitWhileLowHpEvent(20, 27, 90, false));
            Assert.AreEqual(SurgeState.Ready, surge.CurrentState);
            Assert.AreEqual(0, observedStateEvents.Count);

            // Act 2: Trigger Surge properly (wait out 0.45s i-frames, then hit 30 -> 5), complete 5.0s Overload -> Cooldown.
            StepSimulationDuration(coordinator, 0.50f);
            Assert.IsTrue(health.ApplyPlayerHit(25, isTelegraphedBossHit: false));
            Assert.AreEqual(SurgeState.Active, surge.CurrentState);

            StepSimulationDuration(coordinator, 5.00f);
            Assert.AreEqual(SurgeState.Cooldown, surge.CurrentState);
            Assert.AreEqual(25.0f, surge.CooldownRemainingTimer, 0.0001f);
            Assert.AreEqual(0f, health.SurgeShieldTimer, 0.0001f);
            Assert.AreEqual(0f, movement.SurgeSpeedBonus, 0.0001f);

            // Act 3: Hit while in Cooldown and < 30% HP (after i-frames) -> must NOT trigger Surge.
            health.SetMaxHp(100, addPositiveDeltaToCurrent: false);
            health.ApplyHeal(20, allowAboveLowHpThreshold: true); // 25/100 (< 30%)
            int eventsBeforeCooldownHit = observedStateEvents.Count;
            bool cooldownHitApplied = health.ApplyPlayerHit(10, isTelegraphedBossHit: false);

            // Assert 3
            Assert.IsTrue(cooldownHitApplied);
            Assert.AreEqual(15, health.CurrentHp);
            Assert.AreEqual(SurgeState.Cooldown, surge.CurrentState);
            Assert.AreEqual(0f, health.SurgeShieldTimer, 0.0001f);
            Assert.AreEqual(0f, surge.SurgeDamageBonus, 0.0001f);
            Assert.AreEqual(0f, surge.SurgeAttackSpeedBonus, 0.0001f);
            Assert.AreEqual(0f, surge.SurgeSpeedBonus, 0.0001f);
            Assert.AreEqual(eventsBeforeCooldownHit, observedStateEvents.Count);
        }

        /// <summary>
        /// TC-5-1-02 (Decoupled Shield vs Full 5.0s Overload &amp; Cooldown Recovery):
        /// Healing above 30% MaxHP at t = 1.2s allows the 1.5s shield to expire on schedule at t = 1.5s
        /// while retaining all overload buffs through t = 5.0s, then transitions cleanly to Cooldown (25.0s) and Ready.
        /// </summary>
        [UnityTest]
        public IEnumerator SurgeActive_HealedAbove30PercentAt12Seconds_EndsShieldAt15sAndKeepsOverloadTo5sThenCooldownToReady()
        {
            // Arrange
            CreateHarness(
                maxHp: 100,
                initialHp: 15,
                out HealthDamageService health,
                out PlayerMovement movement,
                out SimulationCoordinator coordinator,
                out _,
                out _,
                out LastBreathSurgeController surge);

            yield return null;

            // Trigger via pre-mitigation hit at 15/100 HP.
            Assert.IsFalse(health.ApplyPlayerHit(20, isTelegraphedBossHit: false));
            Assert.AreEqual(SurgeState.Active, surge.CurrentState);

            // Act 1: Step to t = 1.20s, then heal > 30% MaxHP (15 -> 65).
            StepSimulationDuration(coordinator, 1.20f);
            Assert.AreEqual(0.30f, surge.ShieldRemainingTimer, 0.001f);
            Assert.AreEqual(3.80f, surge.OverloadRemainingTimer, 0.001f);

            int healed = health.ApplyHeal(50, allowAboveLowHpThreshold: true);
            Assert.AreEqual(50, healed);
            Assert.AreEqual(65, health.CurrentHp);
            Assert.IsFalse(health.IsLowHp);

            // Act 2: Step 0.30s more to t = 1.50s -> Surge shield expires, overload buffs stay active!
            StepSimulationDuration(coordinator, 0.30f);

            Assert.AreEqual(0f, surge.ShieldRemainingTimer, 0.0001f);
            Assert.AreEqual(0f, health.SurgeShieldTimer, 0.0001f);
            Assert.IsFalse(surge.IsShieldActive);
            Assert.AreEqual(SurgeState.Active, surge.CurrentState);
            Assert.IsTrue(surge.IsSurgeActive);
            Assert.AreEqual(3.50f, surge.OverloadRemainingTimer, 0.001f);

            // Step 0.05s past 1.5s (t = 1.55s) to clear any 1-ULP float remainder on HealthDamageService.SurgeShieldTimer.
            StepSimulationDuration(coordinator, 0.05f);
            Assert.IsFalse(health.IsInvulnerable);
            Assert.AreEqual(SurgeState.Active, surge.CurrentState);
            Assert.AreEqual(0.50f, surge.SurgeDamageBonus, 0.0001f);
            Assert.AreEqual(0.50f, surge.SurgeAttackSpeedBonus, 0.0001f);
            Assert.AreEqual(0.15f, surge.SurgeSpeedBonus, 0.0001f);
            Assert.AreEqual(0.15f, movement.SurgeSpeedBonus, 0.0001f);

            // Act 3: Step remaining 3.45s to t = 5.00s -> transitions Active -> Cooldown and resets modifiers.
            StepSimulationDuration(coordinator, 3.45f);

            Assert.AreEqual(SurgeState.Cooldown, surge.CurrentState);
            Assert.IsFalse(surge.IsSurgeActive);
            Assert.AreEqual(0f, surge.OverloadRemainingTimer, 0.0001f);
            Assert.AreEqual(25.0f, surge.CooldownRemainingTimer, 0.0001f);
            Assert.AreEqual(0f, surge.SurgeDamageBonus, 0.0001f);
            Assert.AreEqual(0f, surge.SurgeAttackSpeedBonus, 0.0001f);
            Assert.AreEqual(0f, surge.SurgeSpeedBonus, 0.0001f);
            Assert.AreEqual(0f, movement.SurgeSpeedBonus, 0.0001f);
            Assert.AreEqual(2, observedStateEvents.Count);
            Assert.AreEqual(new SurgeStateChangedEvent(SurgeState.Active, SurgeState.Cooldown, 25.0f), observedStateEvents[1]);

            // Act 4: Step full 25.0s cooldown -> transitions Cooldown -> Ready.
            StepSimulationDuration(coordinator, 25.0f);

            Assert.AreEqual(SurgeState.Ready, surge.CurrentState);
            Assert.AreEqual(0f, surge.CooldownRemainingTimer, 0.0001f);
            Assert.AreEqual(3, observedStateEvents.Count);
            Assert.AreEqual(new SurgeStateChangedEvent(SurgeState.Cooldown, SurgeState.Ready, 0f), observedStateEvents[2]);
        }

        /// <summary>
        /// TC-5-1-03 (Time Freeze): Opening Level-Up Draft or Pause (<c>Time.timeScale = 0</c>)
        /// freezes remaining Surge shield, overload, and cooldown timers via <see cref="RunStateManager.IsPlaying"/>.
        /// </summary>
        [UnityTest]
        public IEnumerator TickSurge_DraftAndPauseTimeScaleZero_FreezesShieldOverloadAndCooldownTimers()
        {
            // Arrange
            CreateHarness(
                maxHp: 100,
                initialHp: 20,
                out HealthDamageService health,
                out _,
                out SimulationCoordinator coordinator,
                out _,
                out RunStateManager stateManager,
                out LastBreathSurgeController surge);

            yield return null;

            Assert.IsFalse(health.ApplyPlayerHit(25, isTelegraphedBossHit: false));
            StepSimulationDuration(coordinator, 0.50f);
            Assert.AreEqual(1.00f, surge.ShieldRemainingTimer, 0.001f);
            Assert.AreEqual(4.50f, surge.OverloadRemainingTimer, 0.001f);

            // Act 1: Enter Drafting (Time.timeScale = 0f, IsPlaying == false).
            stateManager.RequestDraftPause();
            Assert.AreEqual(RunPhase.Drafting, stateManager.CurrentPhase);
            Assert.AreEqual(0f, Time.timeScale, 0.0001f);
            Assert.IsFalse(stateManager.IsPlaying);

            yield return null;
            yield return null;
            Assert.IsFalse(coordinator.StepSimulation(0.05f));
            surge.TickSurge(0.05f);

            // Assert 1: Shield & Overload frozen while Drafting.
            Assert.AreEqual(1.00f, surge.ShieldRemainingTimer, 0.001f);
            Assert.AreEqual(4.50f, surge.OverloadRemainingTimer, 0.001f);
            Assert.AreEqual(1.00f, health.SurgeShieldTimer, 0.001f);

            // Act 2: Resume from Draft -> timers advance normally.
            stateManager.NotifyDraftFinished();
            Assert.IsTrue(stateManager.IsPlaying);
            Assert.IsTrue(coordinator.StepSimulation(0.05f));
            Assert.AreEqual(0.95f, surge.ShieldRemainingTimer, 0.001f);
            Assert.AreEqual(4.45f, surge.OverloadRemainingTimer, 0.001f);

            // Act 3: Finish Overload -> Cooldown, then Pause (Time.timeScale = 0f).
            StepSimulationDuration(coordinator, 4.45f);
            Assert.AreEqual(SurgeState.Cooldown, surge.CurrentState);
            Assert.AreEqual(25.0f, surge.CooldownRemainingTimer, 0.001f);

            stateManager.TogglePause();
            Assert.AreEqual(RunPhase.Paused, stateManager.CurrentPhase);
            Assert.AreEqual(0f, Time.timeScale, 0.0001f);

            yield return null;
            Assert.IsFalse(coordinator.StepSimulation(0.05f));
            surge.TickSurge(0.05f);

            // Assert 3: Cooldown frozen while Paused, resumes on unpause.
            Assert.AreEqual(25.0f, surge.CooldownRemainingTimer, 0.001f);

            stateManager.TogglePause();
            Assert.IsTrue(stateManager.IsPlaying);
            Assert.IsTrue(coordinator.StepSimulation(0.05f));
            Assert.AreEqual(24.95f, surge.CooldownRemainingTimer, 0.001f);
        }

        /// <summary>
        /// TC-5-1-03 (Death &amp; ResetRun / Skipped Domain Reload):
        /// Player death during unshielded Overload (<c>1.5..5.0s</c>) immediately clears modifiers/timers
        /// into <see cref="SurgeState.Locked"/>, and <see cref="RunLifecycleController.ResetRun"/> restores
        /// <see cref="SurgeState.Ready"/> cleanly even after simulated Domain-Reload-skipped static reset.
        /// </summary>
        [UnityTest]
        public IEnumerator OnPlayerDiedAndResetRun_ClearsModifiersAndTimersAndRestoresReadyAcrossSkippedDomainReload()
        {
            // Arrange
            CreateHarness(
                maxHp: 100,
                initialHp: 20,
                out HealthDamageService health,
                out PlayerMovement movement,
                out SimulationCoordinator coordinator,
                out RunLifecycleController lifecycle,
                out RunStateManager stateManager,
                out LastBreathSurgeController surge);

            yield return null;

            // Trigger Surge and advance to t = 2.0s (unshielded Overload phase).
            Assert.IsFalse(health.ApplyPlayerHit(25, isTelegraphedBossHit: false));
            StepSimulationDuration(coordinator, 2.00f);
            Assert.AreEqual(SurgeState.Active, surge.CurrentState);
            Assert.IsFalse(health.IsInvulnerable);
            Assert.AreEqual(0.50f, surge.SurgeDamageBonus, 0.0001f);

            // Act 1: Inflict lethal hit -> OnPlayerDied fires.
            bool lethalApplied = health.ApplyPlayerHit(25, isTelegraphedBossHit: false);

            // Assert 1: Immediately transitions to Locked and zeroes modifiers/timers.
            Assert.IsTrue(lethalApplied);
            Assert.IsTrue(health.IsDead);
            Assert.AreEqual(RunPhase.Defeat, stateManager.CurrentPhase);
            Assert.AreEqual(SurgeState.Locked, surge.CurrentState);
            Assert.IsFalse(surge.IsSurgeActive);
            Assert.AreEqual(0f, surge.ShieldRemainingTimer, 0.0001f);
            Assert.AreEqual(0f, surge.OverloadRemainingTimer, 0.0001f);
            Assert.AreEqual(0f, surge.CooldownRemainingTimer, 0.0001f);
            Assert.AreEqual(0f, surge.SurgeDamageBonus, 0.0001f);
            Assert.AreEqual(0f, surge.SurgeAttackSpeedBonus, 0.0001f);
            Assert.AreEqual(0f, surge.SurgeSpeedBonus, 0.0001f);
            Assert.AreEqual(0f, movement.SurgeSpeedBonus, 0.0001f);
            Assert.AreEqual(new SurgeStateChangedEvent(SurgeState.Active, SurgeState.Locked, 0f), observedStateEvents[1]);

            // Act 2: RunLifecycleController.ResetRun() restores Ready and clean state.
            lifecycle.ResetRun();

            // Assert 2
            Assert.IsFalse(health.IsDead);
            Assert.AreEqual(RunPhase.Playing, stateManager.CurrentPhase);
            Assert.AreEqual(SurgeState.Ready, surge.CurrentState);
            Assert.AreEqual(0f, surge.SurgeDamageBonus, 0.0001f);
            Assert.AreEqual(0f, surge.SurgeAttackSpeedBonus, 0.0001f);
            Assert.AreEqual(0f, surge.SurgeSpeedBonus, 0.0001f);
            Assert.AreEqual(0f, movement.SurgeSpeedBonus, 0.0001f);
            Assert.AreEqual(new SurgeStateChangedEvent(SurgeState.Locked, SurgeState.Ready, 0f), observedStateEvents[2]);

            // Act 3: Simulate skipped Domain Reload static cleanup + component re-enable, then trigger again.
            GameEventBus.ResetStaticState();
            GameEventBus.OnSurgeStateChanged += HandleSurgeStateChanged;
            surge.enabled = false;
            surge.enabled = true;

            health.ApplyPlayerHit(90, isTelegraphedBossHit: false); // 100 -> 75
            StepSimulationDuration(coordinator, 0.50f);
            health.ApplyPlayerHit(90, isTelegraphedBossHit: false); // 75 -> 50
            StepSimulationDuration(coordinator, 0.50f);
            health.ApplyPlayerHit(90, isTelegraphedBossHit: false); // 50 -> 25 (< 30%)

            // Assert 3: Re-triggers cleanly after ResetRun + skipped Domain Reload.
            Assert.AreEqual(SurgeState.Active, surge.CurrentState);
            Assert.AreEqual(1.5f, health.SurgeShieldTimer, 0.0001f);
            Assert.AreEqual(0.50f, surge.SurgeDamageBonus, 0.0001f);
        }

        /// <summary>
        /// Performance Guardrail: Steady-state <see cref="LastBreathSurgeController.TickSurge"/> across
        /// Ready, Active, and Cooldown phases allocates <c>0 B</c> heap memory per frame.
        /// </summary>
        [UnityTest]
        public IEnumerator TickSurge_SteadyStateReadyActiveAndCooldown_AllocatesZeroBytes()
        {
            // Arrange
            CreateHarness(
                maxHp: 100,
                initialHp: 20,
                out HealthDamageService health,
                out _,
                out SimulationCoordinator coordinator,
                out _,
                out _,
                out LastBreathSurgeController surge);

            yield return null;

            // Warm up one step in Ready.
            coordinator.StepSimulation(0.05f);

            // Assert Ready steady-state 0 B GC.
            Assert.That(() =>
            {
                coordinator.StepSimulation(0.05f);
            }, Is.Not.AllocatingGCMemory());

            // Activate Surge and warm up one step.
            health.ApplyPlayerHit(25, isTelegraphedBossHit: false);
            coordinator.StepSimulation(0.05f);

            // Assert Active steady-state 0 B GC.
            Assert.That(() =>
            {
                coordinator.StepSimulation(0.05f);
            }, Is.Not.AllocatingGCMemory());

            // Advance into Cooldown and warm up one step.
            StepSimulationDuration(coordinator, 5.00f);
            Assert.AreEqual(SurgeState.Cooldown, surge.CurrentState);
            coordinator.StepSimulation(0.05f);

            // Assert Cooldown steady-state 0 B GC.
            Assert.That(() =>
            {
                coordinator.StepSimulation(0.05f);
            }, Is.Not.AllocatingGCMemory());
        }

        private void HandleSurgeStateChanged(SurgeStateChangedEvent evt)
        {
            observedStateEvents.Add(evt);
        }

        private static void StepSimulationDuration(SimulationCoordinator coordinator, float totalSeconds)
        {
            const float step = 0.05f;
            int steps = Mathf.RoundToInt(totalSeconds / step);
            for (int i = 0; i < steps; i++)
            {
                coordinator.StepSimulation(step);
            }
        }

        private void CreateHarness(
            int maxHp,
            int initialHp,
            out HealthDamageService health,
            out PlayerMovement movement,
            out SimulationCoordinator coordinator,
            out RunLifecycleController lifecycle,
            out RunStateManager stateManager,
            out LastBreathSurgeController surge)
        {
            GameObject root = new GameObject("SurgeTestHarness");
            spawnedObjects.Add(root);

            movement = root.AddComponent<PlayerMovement>();
            stateManager = root.AddComponent<RunStateManager>();
            stateManager.Configure(movement, reader: null);
            stateManager.StartPlaying();

            coordinator = root.AddComponent<SimulationCoordinator>();
            coordinator.Configure(stateManager);

            lifecycle = root.AddComponent<RunLifecycleController>();
            lifecycle.Configure(targetPoolService: null);

            health = root.AddComponent<HealthDamageService>();
            health.Configure(targetMaxHp: maxHp, initialHp: initialHp);

            coordinator.RegisterCombat(health);
            lifecycle.RegisterResettable(health);
            lifecycle.RegisterResettable(stateManager);

            SurgeConfigSO runtimeConfig = SurgeConfigSO.CreateRuntimeFallback();
            spawnedObjects.Add(runtimeConfig);

            surge = root.AddComponent<LastBreathSurgeController>();
            surge.Configure(
                targetHealthService: health,
                targetPlayerMovement: movement,
                targetSimulationCoordinator: coordinator,
                targetLifecycleController: lifecycle,
                targetRunStateManager: stateManager,
                targetConfig: runtimeConfig);
        }
    }
}
