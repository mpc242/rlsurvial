using System.Collections.Generic;
using LastSpark.Core.Lifecycle;
using LastSpark.Core.Simulation;
using LastSpark.Core.State;
using LastSpark.Feature.WaveAi;
using LastSpark.Foundation.Config;
using LastSpark.Foundation.Events;
using LastSpark.Foundation.Movement;
using LastSpark.Foundation.Pooling;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Tests.EditMode.WaveAi
{
    /// <summary>
    /// EditMode unit suite for Story 7-1 (<c>TR-wave-ai-001</c>, <c>TR-wave-ai-002</c>,
    /// <c>ADR-0002</c>, <c>ADR-0003</c>): verifies <c>wave_spawn_interval</c> &amp; <c>2.5x</c>
    /// Boss dampener, <c>scaled_enemy_hp</c> (+14%/min, Boss <c>6,784</c> HP), <c>100/100</c>
    /// corner-safe <c>valid_spawn_pos</c>, <c>RunFeatureFlags.IsBossModeEnabled</c> Victory vs Boss
    /// switch at <c>08:00</c>, <c>0:02</c> opener &amp; <c>1:30/3:00/5:00</c> Elite milestones,
    /// non-retry at <c>115</c> regular cap, <c>WaveVariantConfigSO</c>, and <c>ResetRun()</c>.
    /// </summary>
    public sealed class WaveDirectorFormulasTests
    {
        private readonly List<Object> spawnedObjects = new List<Object>();
        private int victoryCount;
        private int bossSpawnedCount;
        private BossSpawnedEvent lastBossSpawned;

        [SetUp]
        public void SetUp()
        {
            GameEventBus.ResetStaticState();
            Time.timeScale = 1f;
            victoryCount = 0;
            bossSpawnedCount = 0;
            lastBossSpawned = default;
            GameEventBus.OnVictoryTriggered += HandleVictory;
            GameEventBus.OnBossSpawned += HandleBossSpawned;
        }

        [TearDown]
        public void TearDown()
        {
            GameEventBus.ResetStaticState();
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

        [Test]
        public void ComputeWaveSpawnInterval_FollowsCurveFloorClampAndBossDampener()
        {
            Assert.AreEqual(1.60f, WaveDirector.ComputeWaveSpawnInterval(0.0f, bossActive: false), 0.001f);
            Assert.AreEqual(0.6634f, WaveDirector.ComputeWaveSpawnInterval(4.0f, bossActive: false), 0.01f);
            Assert.AreEqual(0.28f, WaveDirector.ComputeWaveSpawnInterval(8.0f, bossActive: false), 0.001f);
            Assert.AreEqual(0.70f, WaveDirector.ComputeWaveSpawnInterval(8.0f, bossActive: true), 0.001f);

            // Edge guards for NaN / negative elapsedMinutes
            Assert.AreEqual(1.60f, WaveDirector.ComputeWaveSpawnInterval(-5.0f, bossActive: false), 0.001f);
            Assert.AreEqual(1.60f, WaveDirector.ComputeWaveSpawnInterval(float.NaN, bossActive: false), 0.001f);
        }

        [Test]
        public void ComputeScaledEnemyHp_MatchesSkeletonAtFiveMinutesAndBoss6784AtEightMinutes()
        {
            Assert.AreEqual(18, WaveDirector.ComputeScaledEnemyHp(18f, 0.0f));
            Assert.AreEqual(38, WaveDirector.ComputeScaledEnemyHp(38f, 0.0f));
            Assert.AreEqual(65, WaveDirector.ComputeScaledEnemyHp(38f, 5.0f));
            Assert.AreEqual(6784, WaveDirector.ComputeScaledEnemyHp(3200f, 8.0f));
            Assert.AreEqual(1, WaveDirector.ComputeScaledEnemyHp(0f, 0.0f));
        }

        [Test]
        public void TrySampleValidSpawnPosition_CornerCampingProduces100Of100InBoundsAndSafeDistance()
        {
            Vector2 extremeCorner = new Vector2(23.0f, 15.0f);
            Vector2 negativeCorner = new Vector2(-23.0f, -15.0f);

            for (int i = 0; i < 100; i++)
            {
                bool foundPosCorner = WaveDirector.TrySampleValidSpawnPosition(
                    extremeCorner,
                    ArenaBounds.DefaultHalfWidth,
                    ArenaBounds.DefaultHalfHeight,
                    WaveDirectorConfigSO.DefaultArenaMargin,
                    WaveDirectorConfigSO.DefaultSpawnRingMinRadius,
                    WaveDirectorConfigSO.DefaultSpawnRingMaxRadius,
                    WaveDirectorConfigSO.DefaultMinSafeSpawnDistance,
                    out Vector2 posA);

                Assert.IsTrue(foundPosCorner, $"Sample {i} from (+23,+15) failed.");
                Assert.That(posA.x, Is.InRange(-23.0f, 23.0f));
                Assert.That(posA.y, Is.InRange(-15.0f, 15.0f));
                Assert.GreaterOrEqual(Vector2.Distance(posA, extremeCorner), 12.0f - 0.001f);

                bool foundNegCorner = WaveDirector.TrySampleValidSpawnPosition(
                    negativeCorner,
                    ArenaBounds.DefaultHalfWidth,
                    ArenaBounds.DefaultHalfHeight,
                    WaveDirectorConfigSO.DefaultArenaMargin,
                    WaveDirectorConfigSO.DefaultSpawnRingMinRadius,
                    WaveDirectorConfigSO.DefaultSpawnRingMaxRadius,
                    WaveDirectorConfigSO.DefaultMinSafeSpawnDistance,
                    out Vector2 posB);

                Assert.IsTrue(foundNegCorner, $"Sample {i} from (-23,-15) failed.");
                Assert.That(posB.x, Is.InRange(-23.0f, 23.0f));
                Assert.That(posB.y, Is.InRange(-15.0f, 15.0f));
                Assert.GreaterOrEqual(Vector2.Distance(posB, negativeCorner), 12.0f - 0.001f);
            }
        }

        [Test]
        public void SpawnBatchSize_OpenerAndElitesFollowWaveScheduleAcross480Seconds()
        {
            Assert.AreEqual(1, WaveDirector.ComputeSpawnBatchSize(0f));
            Assert.AreEqual(1, WaveDirector.ComputeSpawnBatchSize(119.9f));
            Assert.AreEqual(2, WaveDirector.ComputeSpawnBatchSize(120f));
            Assert.AreEqual(2, WaveDirector.ComputeSpawnBatchSize(299.9f));
            Assert.AreEqual(3, WaveDirector.ComputeSpawnBatchSize(300f));

            WaveDirector director = CreateHarness(bossModeEnabled: false, out ObjectPoolService pool, out RunStateManager _, out RunLifecycleController _);

            // 0:02 opener -> 3 Skeleton + 1 Bat
            director.TickWave(2.05f);
            Assert.IsTrue(director.OpenerSpawned);
            Assert.GreaterOrEqual(pool.ActiveEnemyCount, 4);

            // 1:30, 3:00, 5:00 priority Elites
            director.SetElapsedSecondsForTest(89.9f);
            director.TickWave(0.2f);
            Assert.AreEqual(1, director.ElitesSpawnedCount);

            director.SetElapsedSecondsForTest(179.9f);
            director.TickWave(0.2f);
            Assert.AreEqual(2, director.ElitesSpawnedCount);

            director.SetElapsedSecondsForTest(299.9f);
            director.TickWave(0.2f);
            Assert.AreEqual(3, director.ElitesSpawnedCount);
        }

        [Test]
        public void EightMinuteMilestone_RespectsIsBossModeEnabledToggleAndVictoryTransition()
        {
            // Case 1: MVP survival Victory (IsBossModeEnabled == false)
            WaveDirector mvpDirector = CreateHarness(bossModeEnabled: false, out _, out RunStateManager mvpState, out _);
            mvpDirector.SetElapsedSecondsForTest(479.8f);
            mvpDirector.TickWave(0.3f);

            Assert.IsTrue(mvpDirector.VictoryTriggered);
            Assert.IsFalse(mvpDirector.BossSpawned);
            Assert.AreEqual(1, victoryCount);
            Assert.AreEqual(RunPhase.Victory, mvpState.CurrentPhase);

            // Case 2: Vertical Slice Boss Mode (IsBossModeEnabled == true)
            victoryCount = 0;
            Time.timeScale = 1f;
            WaveDirector bossDirector = CreateHarness(bossModeEnabled: true, out ObjectPoolService pool, out RunStateManager bossState, out _);
            bossDirector.SetElapsedSecondsForTest(479.8f);
            bossDirector.TickWave(0.3f);

            Assert.IsFalse(bossDirector.VictoryTriggered);
            Assert.IsTrue(bossDirector.BossSpawned);
            Assert.IsTrue(bossDirector.IsBossActive);
            Assert.AreEqual(1, bossSpawnedCount);
            Assert.AreEqual(EnemyType.LordOfShadows, lastBossSpawned.Type);
            Assert.AreEqual(6784f, lastBossSpawned.MaxHp, 0.5f);
            Assert.IsNotNull(bossDirector.ActiveBoss);
            Assert.AreEqual(6784f, bossDirector.ActiveBoss.MaxHp, 0.5f);
            Assert.AreEqual(RunPhase.Playing, bossState.CurrentPhase);
            Assert.Greater(pool.ActivePriorityEnemyCount, 0);

            // Defeating Boss raises Victory once
            bossDirector.ActiveBoss.TakeDamage(7000f);
            GameEventBus.RaiseEnemyKilled(new EnemyKilledEvent(EnemyType.LordOfShadows, Vector2.zero, 100));
            Assert.IsTrue(bossDirector.VictoryTriggered);
            Assert.AreEqual(1, victoryCount);
            Assert.AreEqual(RunPhase.Victory, bossState.CurrentPhase);
        }

        [Test]
        public void RegularEnemyCap115_DoesNotSpinAndResetRunRestoresCleanState()
        {
            WaveDirector director = CreateHarness(bossModeEnabled: true, out ObjectPoolService pool, out RunStateManager state, out RunLifecycleController lifecycle);

            // Saturate all 115 regular enemy slots manually
            const int regularCap = PoolConfigSO.DefaultMaxActiveEnemies - PoolConfigSO.DefaultEliteReservedSlots;
            for (int i = 0; i < regularCap; i++)
            {
                PooledEnemy enemy = pool.AcquireEnemy(new Vector2(5f, 5f));
                Assert.IsNotNull(enemy);
            }

            Assert.AreEqual(regularCap, pool.ActiveRegularEnemyCount);

            // Advance into high batch tick -> regular spawns return null cleanly without throwing/spinning
            director.SetElapsedSecondsForTest(310f);
            int spawnedBefore = director.TotalSpawnedCount;
            Assert.DoesNotThrow(() => director.TickWave(0.5f));
            Assert.AreEqual(regularCap, pool.ActiveRegularEnemyCount);
            // All 3 Elite milestones (1:30, 3:00, 5:00) use reserved priority slots cleanly even at 115/115 regular cap
            Assert.AreEqual(3, pool.ActivePriorityEnemyCount);
            Assert.AreEqual(3, director.ElitesSpawnedCount);
            Assert.GreaterOrEqual(director.TotalSpawnedCount, spawnedBefore);

            // ResetRun restores elapsed = 0, flags = false, and variant rotation cleanly
            WaveVariantConfigSO firstVariant = director.CurrentVariant;
            Assert.IsNotNull(firstVariant);

            lifecycle.ResetRun();
            Assert.AreEqual(0f, director.ElapsedSeconds, 0.0001f);
            Assert.IsFalse(director.OpenerSpawned);
            Assert.AreEqual(0, director.ElitesSpawnedCount);
            Assert.IsFalse(director.BossSpawned);
            Assert.IsFalse(director.IsBossActive);
            Assert.IsFalse(director.VictoryTriggered);
            Assert.IsNull(director.ActiveBoss);
            Assert.AreEqual(0, pool.ActiveEnemyCount);
            Assert.AreEqual(RunPhase.Playing, state.CurrentPhase);
            Assert.IsNotNull(director.CurrentVariant);
            Assert.IsFalse(ReferenceEquals(firstVariant, director.CurrentVariant));
        }

        [Test]
        public void PaceTiers_EscalateByTimeOrLevelAndEmitBossDialogue()
        {
            Assert.AreEqual(1, WaveDirector.ComputePaceTier(0f, 1));
            Assert.AreEqual(2, WaveDirector.ComputePaceTier(90f, 1));
            Assert.AreEqual(2, WaveDirector.ComputePaceTier(20f, 5));
            Assert.AreEqual(3, WaveDirector.ComputePaceTier(210f, 4));
            Assert.AreEqual(3, WaveDirector.ComputePaceTier(40f, 10));
            Assert.AreEqual(4, WaveDirector.ComputePaceTier(360f, 8));
            Assert.AreEqual(4, WaveDirector.ComputePaceTier(60f, 15));

            WaveDirector.GetPaceMultipliers(1, 1, out float rate1, out float hp1, out float spd1, out float kb1);
            WaveDirector.GetPaceMultipliers(2, 5, out float rate2, out float hp2, out float spd2, out _);
            WaveDirector.GetPaceMultipliers(3, 10, out float rate3, out float hp3, out float spd3, out _);
            WaveDirector.GetPaceMultipliers(4, 15, out float rate4, out float hp4, out float spd4, out float kb4);
            WaveDirector.GetPaceMultipliers(4, 20, out _, out float hp4High, out float spd4High, out _);
            Assert.AreEqual(0.60f, rate1, 0.0001f);
            Assert.AreEqual(0.60f, hp1, 0.0001f);
            Assert.AreEqual(0.60f, spd1, 0.0001f);
            Assert.AreEqual(0.62f, rate2, 0.0001f);
            Assert.AreEqual(0.62f, hp2, 0.0001f);
            Assert.AreEqual(0.62f, spd2, 0.0001f);
            Assert.AreEqual(0.64f, rate3, 0.0001f);
            Assert.AreEqual(0.64f, spd3, 0.0001f);
            Assert.AreEqual(0.64f, hp3, 0.0001f);
            Assert.AreEqual(0.66f, rate4, 0.0001f);
            Assert.AreEqual(0.66f, spd4, 0.0001f);
            Assert.AreEqual(0.66f, hp4, 0.0001f);
            Assert.AreEqual(hp4, hp4High, 0.0001f);
            Assert.AreEqual(spd4, spd4High, 0.0001f);
            Assert.Greater(rate4, rate1);
            Assert.Less(kb4, kb1);

            int dialogueCount = 0;
            int lastTier = 0;
            void OnDialogue(BossDialogueEvent _) => dialogueCount++;
            void OnTier(PaceTierChangedEvent e) => lastTier = e.Tier;
            GameEventBus.OnBossDialogue += OnDialogue;
            GameEventBus.OnPaceTierChanged += OnTier;

            WaveDirector director = CreateHarness(bossModeEnabled: true, out _, out _, out _);
            director.TickWave(0.1f);
            Assert.AreEqual(1, lastTier);
            Assert.AreEqual(1, dialogueCount);

            GameEventBus.RaiseXpChanged(new XpChangedEvent(0, 20, 5, 10));
            director.TickWave(0.1f);
            Assert.AreEqual(2, lastTier);
            Assert.AreEqual(2, dialogueCount);

            GameEventBus.OnBossDialogue -= OnDialogue;
            GameEventBus.OnPaceTierChanged -= OnTier;
        }

        private WaveDirector CreateHarness(
            bool bossModeEnabled,
            out ObjectPoolService poolService,
            out RunStateManager stateManager,
            out RunLifecycleController lifecycleController)
        {
            var poolGo = new GameObject("PoolService_WaveTest");
            spawnedObjects.Add(poolGo);
            poolGo.SetActive(false);
            poolService = poolGo.AddComponent<ObjectPoolService>();
            PoolConfigSO poolConfig = PoolConfigSO.CreateDefaultRuntimeInstance();
            spawnedObjects.Add(poolConfig);
            poolService.Configure(poolConfig);
            poolGo.SetActive(true);
            poolService.InitializePools();

            var arenaGo = new GameObject("Arena_WaveTest");
            spawnedObjects.Add(arenaGo);
            var arena = arenaGo.AddComponent<ArenaBounds>();

            var playerGo = new GameObject("Player_WaveTest");
            spawnedObjects.Add(playerGo);

            var lifecycleGo = new GameObject("Lifecycle_WaveTest");
            spawnedObjects.Add(lifecycleGo);
            lifecycleController = lifecycleGo.AddComponent<RunLifecycleController>();
            lifecycleController.Configure(poolService);

            var stateGo = new GameObject("RunState_WaveTest");
            spawnedObjects.Add(stateGo);
            stateManager = stateGo.AddComponent<RunStateManager>();
            stateManager.Configure(null, null);
            stateManager.StartPlaying();
            lifecycleController.RegisterResettable(stateManager);

            var coordinatorGo = new GameObject("Coordinator_WaveTest");
            spawnedObjects.Add(coordinatorGo);
            var coordinator = coordinatorGo.AddComponent<SimulationCoordinator>();
            coordinator.Configure(stateManager);

            RunFeatureFlags flags = RunFeatureFlags.CreateRuntimeInstance(bossModeEnabled: bossModeEnabled);
            spawnedObjects.Add(flags);

            WaveDirectorConfigSO waveCfg = WaveDirectorConfigSO.CreateRuntimeDefault();
            spawnedObjects.Add(waveCfg);

            var directorGo = new GameObject("WaveDirector_Test");
            spawnedObjects.Add(directorGo);
            var director = directorGo.AddComponent<WaveDirector>();
            director.Configure(
                customDirectorConfig: waveCfg,
                customFeatureFlags: flags,
                targetPoolService: poolService,
                targetCoordinator: coordinator,
                targetRunStateManager: stateManager,
                targetLifecycleController: lifecycleController,
                targetArenaBounds: arena,
                targetPlayerTransform: playerGo.transform);

            return director;
        }

        private void HandleVictory()
        {
            victoryCount++;
        }

        private void HandleBossSpawned(BossSpawnedEvent evt)
        {
            bossSpawnedCount++;
            lastBossSpawned = evt;
        }
    }
}
