using System.Collections;
using System.Collections.Generic;
using LastSpark.Core.Health;
using LastSpark.Core.Lifecycle;
using LastSpark.Core.Progression;
using LastSpark.Core.State;
using LastSpark.Foundation.Config;
using LastSpark.Foundation.Events;
using LastSpark.Foundation.Movement;
using LastSpark.Foundation.Pooling;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Game.Tests.PlayMode.XpDraft
{
    /// <summary>
    /// PlayMode integration suite for Story 4-3 (<c>TR-xp-draft-003</c>, <c>ADR-0003</c>, <c>ADR-0006</c>):
    /// sequential multi-level Draft carry-over (<c>Lv1</c> + <c>35</c> XP -&gt; <c>Lv3</c> + <c>5</c> remainder),
    /// <c>0.2s</c> unscaled input guard clamped at <c>0.05s</c> per step, <c>0.25s</c> post-draft grace without
    /// truncating <c>1.5s</c> Surge shield, and immediate queued Draft abort on <see cref="GameEventBus.OnPlayerDied"/>.
    /// </summary>
    public sealed class DraftQueueAndStateTests
    {
        private readonly List<Object> spawnedObjects = new List<Object>();
        private int presentedCount;
        private int closedCount;
        private int abortedCount;

        private sealed class StubWeaponService : IAutoWeaponService
        {
            private readonly Dictionary<string, int> breakdown = new Dictionary<string, int>();
            public List<DraftCardDefinition> Candidates { get; } = new List<DraftCardDefinition>(8);
            public List<string> AppliedIds { get; } = new List<string>(8);
            public int OwnedWeaponCount { get; set; } = 1;
            public int OwnedPassiveCount { get; set; }
            public float FallbackDamageBonus { get; private set; }

            public IReadOnlyList<DraftCardDefinition> GetEligibleUpgrades() => Candidates;

            public void ApplyUpgradeChoice(string upgradeId) => AppliedIds.Add(upgradeId);

            public void ApplyFallbackDamageBonus(float delta) =>
                FallbackDamageBonus = Mathf.Clamp(FallbackDamageBonus + delta, 0f, XpDraftService.MaxFallbackDamageBonus);

            public IReadOnlyDictionary<string, int> GetWeaponDamageBreakdown() => breakdown;
        }

        [SetUp]
        public void SetUp()
        {
            GameEventBus.ClearAllListeners();
            Time.timeScale = 1f;
            presentedCount = 0;
            closedCount = 0;
            abortedCount = 0;
        }

        [TearDown]
        public void TearDown()
        {
            GameEventBus.ClearAllListeners();
            Time.timeScale = 1f;

            for (int i = spawnedObjects.Count - 1; i >= 0; i--)
            {
                Object target = spawnedObjects[i];
                if (target != null)
                {
                    Object.DestroyImmediate(target);
                }
            }

            spawnedObjects.Clear();
        }

        /// <summary>
        /// AC-1 Sequential Multi-Level Carry-Over &amp; 0.2s Guard: Lv1 (0/10 XP, 30 needed for Lv3) collecting
        /// a 35 XP gem pauses at Time.timeScale = 0 with LockMovement(true), rejects selection at 0.1s, processes
        /// 2 sequential drafts without unpausing mid-queue, and resumes at Lv3 with 5 remainder XP and unlocked movement.
        /// </summary>
        [UnityTest]
        public IEnumerator MultiLevelXpCarryOver_OpensSequentialDrafts_Honors02sGuardAndResumesLv3With5Remainder()
        {
            CreateHarness(
                out XpDraftService xpService,
                out RunStateManager stateManager,
                out HealthDamageService healthService,
                out PlayerMovement movement,
                out StubWeaponService weaponService);

            xpService.OnDraftPresented += HandleDraftPresented;
            xpService.OnDraftClosed += HandleDraftClosed;
            yield return null;

            // Collect 35 XP gem -> Lv1 (10) + Lv2 (20) = 30 XP -> Lv3 with 5 remainder XP & 2 queued drafts.
            xpService.AddXp(35);

            Assert.AreEqual(3, xpService.CurrentLevel);
            Assert.AreEqual(5, xpService.CurrentXp);
            Assert.AreEqual(2, xpService.PendingDraftCount);
            Assert.IsTrue(xpService.IsDraftOpen);
            Assert.AreEqual(1, presentedCount);
            Assert.AreEqual(RunPhase.Drafting, stateManager.CurrentPhase);
            Assert.AreEqual(0f, Time.timeScale, 0.0001f);
            Assert.IsTrue(movement.IsMovementLocked);
            Assert.IsFalse(stateManager.IsDraftInputUnlocked);

            // At 0.10s (< 0.20s guard), card selection must be rejected cleanly.
            stateManager.TickDraftInputGuard(0.05f);
            stateManager.TickDraftInputGuard(0.05f);
            Assert.AreEqual(0.10f, stateManager.DraftInputGuardRemaining, 0.001f);
            Assert.IsFalse(xpService.TrySelectDraftCard(0), "Click at 0.1s inside 0.2s guard must be rejected.");
            Assert.AreEqual(0, weaponService.AppliedIds.Count);
            Assert.AreEqual(2, xpService.PendingDraftCount);

            // Finish remaining 0.10s to unlock card 1 -> must immediately advance to draft 2 and reset guard to 0.2s.
            stateManager.TickDraftInputGuard(0.05f);
            stateManager.TickDraftInputGuard(0.05f);
            Assert.IsTrue(stateManager.IsDraftInputUnlocked);
            Assert.IsTrue(xpService.TrySelectDraftCard(0));

            Assert.AreEqual(1, weaponService.AppliedIds.Count);
            Assert.AreEqual(1, xpService.PendingDraftCount);
            Assert.IsTrue(xpService.IsDraftOpen);
            Assert.AreEqual(2, presentedCount);
            Assert.AreEqual(0f, Time.timeScale, 0.0001f, "Time.timeScale must remain 0 between queued Draft selections.");
            Assert.IsTrue(movement.IsMovementLocked);
            Assert.IsFalse(stateManager.IsDraftInputUnlocked, "2nd queued Draft must re-arm the 0.2s click guard.");

            // Unlock guard via unscaled updates on the 2nd draft and select final card -> resumes Playing at Lv3.
            for (int i = 0; i < 4; i++)
            {
                stateManager.TickDraftInputGuard(0.05f);
            }

            Assert.IsTrue(xpService.TrySelectDraftCard(0));
            Assert.AreEqual(2, weaponService.AppliedIds.Count);
            Assert.AreEqual(0, xpService.PendingDraftCount);
            Assert.IsFalse(xpService.IsDraftOpen);
            Assert.AreEqual(1, closedCount);
            Assert.AreEqual(RunPhase.Playing, stateManager.CurrentPhase);
            Assert.AreEqual(1f, Time.timeScale, 0.0001f);
            Assert.IsFalse(movement.IsMovementLocked);
            Assert.GreaterOrEqual(healthService.InvulnTimer, 0.25f);
            Assert.IsTrue(healthService.IsInvulnerable);
        }

        /// <summary>
        /// Delta Spike Guardrail: verifies an unscaled delta spike (0.5s) steps at most 0.05s per tick
        /// so the 0.2s input guard cannot be skipped in a single lag frame.
        /// </summary>
        [UnityTest]
        public IEnumerator DraftInputGuard_LargeDeltaSpike_ClampsStepTo005sPerTick()
        {
            CreateHarness(
                out XpDraftService xpService,
                out RunStateManager stateManager,
                out _,
                out _,
                out _);
            yield return null;

            xpService.AddXp(10);
            Assert.IsTrue(xpService.IsDraftOpen);
            Assert.AreEqual(0.20f, stateManager.DraftInputGuardRemaining, 0.001f);

            // Feed 0.50s spike once -> must clamp to 0.05s, leaving 0.15s remaining (locked).
            stateManager.TickDraftInputGuard(0.50f);
            Assert.AreEqual(0.15f, stateManager.DraftInputGuardRemaining, 0.001f);
            Assert.IsFalse(stateManager.IsDraftInputUnlocked);
            Assert.IsFalse(xpService.TrySelectDraftCard(0));
        }

        /// <summary>
        /// AC-2 Post-Draft 0.25s Grace vs Surge 1.5s Shield: verifies completing a Draft grants &gt;= 0.25s
        /// invulnerability normally and never shortens an active 1.5s Surge shield.
        /// </summary>
        [UnityTest]
        public IEnumerator FinalDraftCompletion_Activates025sGrace_WithoutShortening15sSurgeShield()
        {
            CreateHarness(
                out XpDraftService xpService,
                out RunStateManager stateManager,
                out HealthDamageService healthService,
                out _,
                out _);
            yield return null;

            // Activate 1.5s Surge shield before Draft closes -> ActivatePostDraftGrace(0.25f) must preserve 1.5s.
            healthService.ActivateSurgeShield(1.5f);
            Assert.AreEqual(1.5f, healthService.SurgeShieldTimer, 0.001f);

            xpService.AddXp(10);
            for (int i = 0; i < 4; i++)
            {
                stateManager.TickDraftInputGuard(0.05f);
            }

            Assert.IsTrue(xpService.TrySelectDraftCard(0));
            Assert.AreEqual(RunPhase.Playing, stateManager.CurrentPhase);
            Assert.AreEqual(1.5f, healthService.SurgeShieldTimer, 0.001f,
                "Post-draft ActivatePostDraftGrace(0.25f) must never shorten an active 1.5s Surge shield.");
            Assert.GreaterOrEqual(healthService.InvulnTimer, 0.25f);
        }

        /// <summary>
        /// AC-3 Dead Draft Abort: verifies GameEventBus.OnPlayerDied while multi-level drafts are open/queued
        /// immediately clears pendingDraftCount, closes Draft, transitions cleanly to Defeat, and resets cleanly.
        /// </summary>
        [UnityTest]
        public IEnumerator OnPlayerDied_DuringQueuedDraft_AbortsPendingQueueAndEntersDefeat()
        {
            CreateHarness(
                out XpDraftService xpService,
                out RunStateManager stateManager,
                out HealthDamageService healthService,
                out PlayerMovement movement,
                out _);

            xpService.OnDraftAborted += HandleDraftAborted;
            xpService.OnDraftClosed += HandleDraftClosed;
            yield return null;

            xpService.AddXp(35);
            Assert.AreEqual(2, xpService.PendingDraftCount);
            Assert.IsTrue(xpService.IsDraftOpen);
            Assert.AreEqual(RunPhase.Drafting, stateManager.CurrentPhase);

            // Simulate fatal hit / player death firing OnPlayerDied while Draft queue is active.
            GameEventBus.RaisePlayerDied(0, healthService.MaxHp);

            Assert.AreEqual(0, xpService.PendingDraftCount);
            Assert.IsFalse(xpService.IsDraftOpen);
            Assert.AreEqual(0, xpService.ActiveDraftCards.Count);
            Assert.AreEqual(1, abortedCount);
            Assert.AreEqual(1, closedCount);
            Assert.AreEqual(RunPhase.Defeat, stateManager.CurrentPhase);
            Assert.IsTrue(movement.IsMovementLocked);

            // Subsequent late XP or selection after death must stay ignored.
            xpService.AddXp(50);
            Assert.AreEqual(0, xpService.PendingDraftCount);
            Assert.IsFalse(xpService.IsDraftOpen);
            Assert.IsFalse(xpService.TrySelectDraftCard(0));
        }

        /// <summary>
        /// Terminal Precedence, ResetRun &amp; OnDestroy Cleanup: verifies late XP during <see cref="RunPhase.Victory"/>
        /// never overwrites Victory with Defeat, <see cref="RunLifecycleController.ResetRun"/> cleanly restarts a 2nd run
        /// from Defeat/Drafting, and <see cref="RunStateManager"/> <c>OnDestroy</c> restores <c>Time.timeScale = 1f</c>.
        /// </summary>
        [UnityTest]
        public IEnumerator VictoryPrecedence_ResetRun_AndOnDestroy_NeverCorruptTerminalStateAndRestoreTimeScale()
        {
            CreateHarnessWithLifecycle(
                out XpDraftService xpService,
                out RunStateManager stateManager,
                out _,
                out PlayerMovement movement,
                out _,
                out RunLifecycleController lifecycle);
            yield return null;

            // 1. Victory must never be overwritten by late AddXp(35).
            stateManager.TriggerVictory();
            xpService.AddXp(35);
            Assert.AreEqual(RunPhase.Victory, stateManager.CurrentPhase);
            Assert.AreEqual(0, xpService.PendingDraftCount);
            Assert.IsFalse(xpService.IsDraftOpen);

            // 2. Defeat after Victory is also blocked until ResetRun(); ResetRun() restores clean Playing state.
            stateManager.TriggerDefeat();
            Assert.AreEqual(RunPhase.Victory, stateManager.CurrentPhase);

            lifecycle.ResetRun();
            Assert.AreEqual(RunPhase.Playing, stateManager.CurrentPhase);
            Assert.AreEqual(1f, Time.timeScale, 0.0001f);
            Assert.IsFalse(movement.IsMovementLocked);
            Assert.AreEqual(0f, stateManager.DraftInputGuardRemaining, 0.0001f);
            Assert.AreEqual(1, xpService.CurrentLevel);
            Assert.AreEqual(0, xpService.CurrentXp);
            Assert.AreEqual(0, xpService.PendingDraftCount);

            // 3. Second run opens Draft (Time.timeScale = 0) and destroying RunStateManager restores Time.timeScale = 1.
            xpService.AddXp(10);
            Assert.IsTrue(xpService.IsDraftOpen);
            Assert.AreEqual(0f, Time.timeScale, 0.0001f);

            Object.DestroyImmediate(stateManager.gameObject);
            Assert.AreEqual(1f, Time.timeScale, 0.0001f, "RunStateManager.OnDestroy must restore Time.timeScale = 1f.");
        }

        private void CreateHarness(
            out XpDraftService xpService,
            out RunStateManager stateManager,
            out HealthDamageService healthService,
            out PlayerMovement movement,
            out StubWeaponService weaponService)
        {
            CreateHarnessWithLifecycle(
                out xpService,
                out stateManager,
                out healthService,
                out movement,
                out weaponService,
                out _);
        }

        private void CreateHarnessWithLifecycle(
            out XpDraftService xpService,
            out RunStateManager stateManager,
            out HealthDamageService healthService,
            out PlayerMovement movement,
            out StubWeaponService weaponService,
            out RunLifecycleController lifecycle)
        {
            var poolHost = new GameObject("Pool_QueueTest");
            spawnedObjects.Add(poolHost);
            poolHost.SetActive(false);
            var poolService = poolHost.AddComponent<ObjectPoolService>();
            PoolConfigSO poolConfig = PoolConfigSO.CreateDefaultRuntimeInstance();
            spawnedObjects.Add(poolConfig);
            poolService.Configure(poolConfig);

            var playerHost = new GameObject("Player_QueueTest");
            spawnedObjects.Add(playerHost);
            movement = playerHost.AddComponent<PlayerMovement>();

            healthService = playerHost.AddComponent<HealthDamageService>();
            healthService.Configure(targetMaxHp: 100, initialHp: 100);

            var stateHost = new GameObject("RunStateManager_QueueTest");
            spawnedObjects.Add(stateHost);
            stateManager = stateHost.AddComponent<RunStateManager>();
            stateManager.Configure(movement);
            stateManager.StartPlaying();

            weaponService = new StubWeaponService();
            weaponService.Candidates.Add(new DraftCardDefinition("wpn_lantern", "Lantern", "Lv2", UpgradeSlotCategory.Weapon, DraftCardKind.WeaponUpgrade, 1, 2, 3, true));
            weaponService.Candidates.Add(new DraftCardDefinition("pas_magnet", "Magnet", "Lv1", UpgradeSlotCategory.Passive, DraftCardKind.PassiveUpgrade, 0, 1, 3, false));
            weaponService.Candidates.Add(new DraftCardDefinition("pas_haste", "Haste", "Lv1", UpgradeSlotCategory.Passive, DraftCardKind.PassiveUpgrade, 0, 1, 3, false));

            RunFeatureFlags flags = RunFeatureFlags.CreateRuntimeInstance(metaProgressionEnabled: false);
            spawnedObjects.Add(flags);
            XpDraftConfigSO xpConfig = XpDraftConfigSO.CreateRuntimeDefault();
            spawnedObjects.Add(xpConfig);

            var xpHost = new GameObject("XpDraftService_QueueTest");
            spawnedObjects.Add(xpHost);
            xpService = xpHost.AddComponent<XpDraftService>();
            xpService.Configure(poolService, playerHost.transform, xpConfig);
            xpService.ConfigureDraftDependencies(healthService, weaponService, flags, stateManager);

            var lifecycleHost = new GameObject("Lifecycle_QueueTest");
            spawnedObjects.Add(lifecycleHost);
            lifecycle = lifecycleHost.AddComponent<RunLifecycleController>();
            lifecycle.Configure(poolService);
            lifecycle.RegisterResettable(healthService);
            lifecycle.RegisterResettable(stateManager);
            lifecycle.RegisterResettable(xpService);
        }

        private void HandleDraftPresented(IReadOnlyList<DraftCardDefinition> cards, int remainingQueue)
        {
            presentedCount++;
        }

        private void HandleDraftClosed()
        {
            closedCount++;
        }

        private void HandleDraftAborted()
        {
            abortedCount++;
        }
    }
}
