using System.Collections;
using System.Collections.Generic;
using LastSpark.Core.Health;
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
using UnityEngine.Profiling;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;
using Object = UnityEngine.Object;

namespace Game.Tests.PlayMode.WaveAi
{
    /// <summary>
    /// PlayMode integration suite for Story 7-2 (<c>TR-wave-ai-001</c>, <c>TR-wave-ai-002</c>,
    /// <c>ADR-0001</c>, <c>ADR-0002</c>, <c>ADR-0003</c>): verifies <c>0 B/frame</c> GC
    /// <c>SpatialHashGrid2D</c> steering &amp; <c>flipX</c> across <c>120</c> active enemies,
    /// <c>115</c> regular cap + <c>5</c> priority Elite/Boss eviction, stray regular despawn
    /// (<c>&gt; 24.0u</c>, <c>0 OnEnemyKilled</c>) vs Elite reposition (<c>&gt; 26.0u</c>), knockback resistance
    /// (<c>-50%</c> Elite, <c>-80%</c> Boss), Boss <c>1.0s [!]</c> telegraph pause under <c>Time.timeScale == 0</c>,
    /// and Boss defeat emitting <c>OnVictoryTriggered</c> cleanly.
    /// </summary>
    public sealed class WaveSteeringAndBossTelegraphTests
    {
        private readonly List<Object> spawnedObjects = new List<Object>();
        private int enemyKilledCount;
        private int victoryCount;
        private bool lastDamageWasTelegraphedBossHit;
        private int telegraphEventsCount;

        private struct WaveHarness
        {
            public ObjectPoolService PoolService;
            public RunLifecycleController Lifecycle;
            public RunStateManager StateManager;
            public SimulationCoordinator Coordinator;
            public HealthDamageService HealthService;
            public WaveDirector Director;
            public EnemySteering2D Steering;
            public Transform PlayerTransform;
        }

        [SetUp]
        public void SetUp()
        {
            GameEventBus.ResetStaticState();
            Time.timeScale = 1f;
            enemyKilledCount = 0;
            victoryCount = 0;
            lastDamageWasTelegraphedBossHit = false;
            telegraphEventsCount = 0;

            GameEventBus.OnEnemyKilled += HandleEnemyKilled;
            GameEventBus.OnVictoryTriggered += HandleVictory;
            GameEventBus.OnPlayerDamaged += HandlePlayerDamaged;
            GameEventBus.OnBossTelegraphChanged += HandleBossTelegraph;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            GameEventBus.ResetStaticState();
            Time.timeScale = 1f;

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
        /// AC-1: <c>120</c> active enemies steer kinematically via <c>2x2 SpatialHashGrid2D</c>
        /// (<c>&lt;= 6</c> neighbors, <c>flipX</c> directional update) with <c>0 B/frame</c> main-thread GC.
        /// </summary>
        [UnityTest]
        public IEnumerator SpatialGridSteering_120ActiveEnemiesFlipXAndZeroGcOnMainThread()
        {
            WaveHarness h = CreateHarness(bossModeEnabled: true);
            EnemyConfigSO batCfg = CreateEnemyConfig(EnemyType.Bat, 20f, 4.2f, false);

            // Spawn 120 enemies clustered near player to force dense neighbor queries (including priority slots)
            for (int i = 0; i < 115; i++)
            {
                float x = (i % 2 == 0) ? 3.5f + (i % 5) * 0.2f : -3.5f - (i % 5) * 0.2f;
                float y = ((i % 7) - 3) * 0.25f;
                Assert.IsNotNull(h.PoolService.AcquireEnemy(batCfg, new Vector2(x, y)));
            }

            EnemyConfigSO eliteCfg = CreateEnemyConfig(EnemyType.ElitePumpkinLord, 320f, 3.4f, true);
            for (int i = 0; i < 5; i++)
            {
                Assert.IsNotNull(h.PoolService.AcquireEnemy(eliteCfg, new Vector2(4.0f, (i - 2) * 0.3f)));
            }

            Assert.AreEqual(120, h.PoolService.ActiveEnemyCount);
            yield return null;

            // Warm up steering & SpatialGrid paths
            for (int w = 0; w < 3; w++)
            {
                h.Coordinator.StepSimulation(0.016f);
            }

            Recorder gcRecorder = Recorder.Get("GC.Alloc");
            gcRecorder.enabled = false;
            gcRecorder.FilterToCurrentThread();

            gcRecorder.enabled = true;
            for (int f = 0; f < 10; f++)
            {
                h.Coordinator.StepSimulation(0.016f);
            }
            gcRecorder.enabled = false;

            Assert.AreEqual(120, h.Steering.LastSteeredCount);
            Assert.LessOrEqual(h.Steering.LastMaxNeighborsChecked, EnemySteering2D.DefaultMaxSeparationNeighbors);
            Assert.AreEqual(0, gcRecorder.sampleBlockCount, $"Expected 0 B steady-state GC, got {gcRecorder.sampleBlockCount} blocks.");
            Assert.That(() => { h.Coordinator.StepSimulation(0.016f); }, Is.Not.AllocatingGCMemory());

            // Verify directional flipX tracking left vs right of PlayerPosition
            PooledEnemy rightSide = h.PoolService.GetPooledInstanceAt(PoolCategory.Enemy, 0).GetComponent<PooledEnemy>();
            PooledEnemy leftSide = h.PoolService.GetPooledInstanceAt(PoolCategory.Enemy, 1).GetComponent<PooledEnemy>();
            rightSide.SetSteeredPosition(new Vector2(6.0f, 0f));
            leftSide.SetSteeredPosition(new Vector2(-6.0f, 0f));
            h.Steering.TickSteering(0.02f);

            Assert.IsTrue(rightSide.GetComponent<SpriteRenderer>().flipX, "Enemy on right (+X) chasing left toward player must flipX = true.");
            Assert.IsFalse(leftSide.GetComponent<SpriteRenderer>().flipX, "Enemy on left (-X) chasing right toward player must flipX = false.");
        }

        /// <summary>
        /// AC-2: Regular enemy <c>&gt; 24.0u</c> releases back to pool with <c>0 OnEnemyKilled</c>,
        /// Elite <c>&gt; 26.0u</c> repositions onto spawn ring preserving HP, and knockback scales
        /// (<c>100%</c> regular vs <c>-50%</c> Elite vs <c>-80%</c> Boss).
        /// </summary>
        [UnityTest]
        public IEnumerator StrayDespawnVsEliteRepositionAndKnockbackResistance_PassesAllRules()
        {
            WaveHarness h = CreateHarness(bossModeEnabled: true);
            EnemyConfigSO skeletonCfg = CreateEnemyConfig(EnemyType.Skeleton, 50f, 3.0f, false);
            EnemyConfigSO eliteCfg = CreateEnemyConfig(EnemyType.ElitePumpkinLord, 320f, 3.4f, true);
            EnemyConfigSO bossCfg = CreateEnemyConfig(EnemyType.LordOfShadows, 3200f, 3.2f, true);

            PooledEnemy straySkeleton = h.PoolService.AcquireEnemy(skeletonCfg, new Vector2(23.5f, 0f));
            h.PlayerTransform.position = new Vector3(-2.0f, 0f, 0f); // distance = 25.5u > 24.0u

            PooledEnemy farElite = h.PoolService.AcquireEnemy(eliteCfg, new Vector2(23.5f, 12.0f)); // dist > 26.0u from (-2, 0)
            farElite.SetHp(250f);

            yield return null;

            h.Steering.TickSteering(0.016f);

            Assert.IsTrue(straySkeleton.IsPooled, "Regular enemy > 24.0u away must return cleanly to pool.");
            Assert.AreEqual(0, enemyKilledCount, "Stray despawn must NEVER emit OnEnemyKilled or drop XP.");
            Assert.AreEqual(1, h.Steering.LastStrayDespawnCount);

            Assert.IsFalse(farElite.IsPooled, "Elite > 26.0u away must NEVER despawn.");
            Assert.AreEqual(250f, farElite.CurrentHp, 0.01f, "Repositioned Elite must retain its exact current HP.");
            Assert.GreaterOrEqual(h.Steering.LastEliteRepositionCount, 1);
            float newEliteDist = Vector2.Distance(farElite.transform.position, h.PlayerTransform.position);
            Assert.GreaterOrEqual(newEliteDist, 12.0f - 0.01f);
            Assert.That(farElite.transform.position.x, Is.InRange(-23.0f, 23.0f));
            Assert.That(farElite.transform.position.y, Is.InRange(-15.0f, 15.0f));

            // Knockback resistance: regular = 100% (1.0u), Elite = 50% (0.5u), Boss = 20% (0.2u)
            PooledEnemy regBat = h.PoolService.AcquireEnemy(CreateEnemyConfig(EnemyType.Bat, 18f, 4.2f, false), Vector2.zero);
            PooledEnemy boss = h.PoolService.AcquireEnemy(bossCfg, Vector2.zero);
            farElite.SetSteeredPosition(Vector2.zero);

            regBat.ApplyKnockback(Vector2.right);
            farElite.ApplyKnockback(Vector2.right);
            boss.ApplyKnockback(Vector2.right);

            Assert.AreEqual(1.00f, regBat.transform.position.x, 0.001f);
            Assert.AreEqual(0.50f, farElite.transform.position.x, 0.001f);
            Assert.AreEqual(0.20f, boss.transform.position.x, 0.001f);
        }

        /// <summary>
        /// AC-3: Boss <c>1.0s [!]</c> telegraph freezes cleanly under <c>Time.timeScale == 0</c> Draft,
        /// delivers <c>is_telegraphed_boss_hit = true</c> damage only after <c>1.0s</c> of active play,
        /// and Boss defeat at <c>0</c> HP triggers <c>OnVictoryTriggered</c> once.
        /// </summary>
        [UnityTest]
        public IEnumerator BossTelegraph_FreezesDuringDraftDealsHitAfterOneActiveSecondAndDefeatTriggersVictory()
        {
            WaveHarness h = CreateHarness(bossModeEnabled: true);
            yield return null;

            // Jump to 8:00 Boss encounter
            h.Director.SetElapsedSecondsForTest(479.8f);
            h.Coordinator.StepSimulation(0.05f);
            h.Coordinator.StepSimulation(0.05f);
            h.Coordinator.StepSimulation(0.05f);
            h.Coordinator.StepSimulation(0.05f);
            h.Coordinator.StepSimulation(0.05f);
            Assert.IsTrue(h.Director.BossSpawned);
            Assert.IsNotNull(h.Director.ActiveBoss);

            // Place Player inside Boss telegraph blast radius (1.5u < 3.2u) and start 1.0s [!] windup
            h.PlayerTransform.position = h.Director.ActiveBoss.transform.position + new Vector3(1.5f, 0f, 0f);
            Assert.IsTrue(h.Director.TriggerBossTelegraphNow());
            Assert.IsTrue(h.Director.IsBossTelegraphActive);
            Assert.Greater(telegraphEventsCount, 0);

            // Advance 0.6s active play -> still winding up, 0 damage dealt
            for (int i = 0; i < 12; i++)
            {
                h.Coordinator.StepSimulation(0.05f);
            }

            Assert.IsTrue(h.Director.IsBossTelegraphActive);
            Assert.AreEqual(100, h.HealthService.CurrentHp, "Boss telegraph must NOT deal damage before 1.0s completes.");

            // Pause into Level-Up Draft (Time.timeScale = 0) -> freeze telegraph completely
            h.StateManager.RequestDraftPause();
            Assert.IsFalse(h.StateManager.IsPlaying);
            float frozenProgress = h.Director.BossTelegraphProgress01;
            for (int i = 0; i < 20; i++)
            {
                h.Director.TickWave(0.05f);
            }

            Assert.AreEqual(frozenProgress, h.Director.BossTelegraphProgress01, 0.0001f, "Telegraph timer must freeze during Draft.");
            Assert.AreEqual(100, h.HealthService.CurrentHp);

            // Exit Draft back into active play -> finish remaining 0.4s -> deals capped 40 Boss AoE damage
            h.StateManager.NotifyDraftFinished();
            Assert.IsTrue(h.StateManager.IsPlaying);

            for (int i = 0; i < 10; i++)
            {
                h.Coordinator.StepSimulation(0.05f);
            }

            Assert.IsFalse(h.Director.IsBossTelegraphActive);
            Assert.IsTrue(lastDamageWasTelegraphedBossHit, "Resolved Boss AoE must flag isTelegraphedBossHit = true.");
            Assert.AreEqual(60, h.HealthService.CurrentHp, "Boss 40 AoE damage at 100 HP respects 40% cap (60 HP left).");

            // Defeating Boss mid-telegraph clears telegraph cleanly and emits Victory once
            h.Director.TriggerBossTelegraphNow();
            Assert.IsTrue(h.Director.IsBossTelegraphActive);
            h.HealthService.ApplyEnemyDamage(h.Director.ActiveBoss, 10000f);
            Assert.IsFalse(h.Director.IsBossTelegraphActive);
            Assert.IsTrue(h.Director.VictoryTriggered);
            Assert.AreEqual(1, victoryCount);
            Assert.AreEqual(RunPhase.Victory, h.StateManager.CurrentPhase);
        }

        [UnityTest]
        public IEnumerator BossPhase2Transition_RecolorsAtHalfHpEmitsDialogueAndRotatesPhase2Patterns()
        {
            WaveHarness h = CreateHarness(bossModeEnabled: true);
            yield return null;

            int bossPhaseSeen = 1;
            int dialogueCount = 0;
            bool lastDialogueEnraged = false;
            void OnPhase(BossPhaseChangedEvent e) => bossPhaseSeen = e.Phase;
            void OnDialogue(BossDialogueEvent e)
            {
                dialogueCount++;
                lastDialogueEnraged = e.IsPhase2Enraged;
            }

            GameEventBus.OnBossPhaseChanged += OnPhase;
            GameEventBus.OnBossDialogue += OnDialogue;

            h.Director.SetElapsedSecondsForTest(479.8f);
            for (int i = 0; i < 6; i++)
            {
                h.Coordinator.StepSimulation(0.05f);
            }

            Assert.IsTrue(h.Director.BossSpawned);
            PooledEnemy boss = h.Director.ActiveBoss;
            Assert.IsNotNull(boss);
            Assert.AreEqual(1, h.Director.BossPhase);
            Assert.IsFalse(boss.IsBossPhase2Enraged);
            int dialoguesAtSpawn = dialogueCount;

            // Drop Boss below 50% HP (but keep alive) -> triggers Phase 2 transition + crimson recolor + dialogue
            h.HealthService.ApplyEnemyDamage(boss, boss.MaxHp * 0.55f);
            h.Coordinator.StepSimulation(0.05f);

            Assert.AreEqual(2, h.Director.BossPhase);
            Assert.AreEqual(2, bossPhaseSeen);
            Assert.IsTrue(boss.IsBossPhase2Enraged);
            Assert.IsTrue(h.Director.IsBossTransforming);
            Assert.IsTrue(boss.IsInvulnerable);
            Assert.Greater(dialogueCount, dialoguesAtSpawn);
            Assert.IsTrue(lastDialogueEnraged);
            Assert.Greater(boss.MoveSpeed, boss.ActiveConfig != null ? boss.ActiveConfig.MoveSpeed : 0f);

            // Advance past 0.9s transition -> Boss attacks across Phase 2 cycle (Dash + Abyssal Barrage + Slam)
            for (int i = 0; i < 90; i++)
            {
                h.Coordinator.StepSimulation(0.05f);
            }

            Assert.IsFalse(h.Director.IsBossTransforming);
            Assert.IsFalse(boss.IsInvulnerable);

            GameEventBus.OnBossPhaseChanged -= OnPhase;
            GameEventBus.OnBossDialogue -= OnDialogue;
        }

        private WaveHarness CreateHarness(bool bossModeEnabled)
        {
            var poolGo = new GameObject("Pool_WavePlayTest");
            spawnedObjects.Add(poolGo);
            poolGo.SetActive(false);
            var pool = poolGo.AddComponent<ObjectPoolService>();
            PoolConfigSO poolCfg = PoolConfigSO.CreateDefaultRuntimeInstance();
            spawnedObjects.Add(poolCfg);
            pool.Configure(poolCfg);
            poolGo.SetActive(true);

            var arenaGo = new GameObject("Arena_WavePlayTest");
            spawnedObjects.Add(arenaGo);
            var arena = arenaGo.AddComponent<ArenaBounds>();

            var playerGo = new GameObject("Player_WavePlayTest");
            spawnedObjects.Add(playerGo);

            var lifecycleGo = new GameObject("Lifecycle_WavePlayTest");
            spawnedObjects.Add(lifecycleGo);
            var lifecycle = lifecycleGo.AddComponent<RunLifecycleController>();
            lifecycle.Configure(pool);

            var stateGo = new GameObject("RunState_WavePlayTest");
            spawnedObjects.Add(stateGo);
            var state = stateGo.AddComponent<RunStateManager>();
            state.Configure(null, null);
            state.StartPlaying();
            lifecycle.RegisterResettable(state);

            var coordGo = new GameObject("Coordinator_WavePlayTest");
            spawnedObjects.Add(coordGo);
            var coordinator = coordGo.AddComponent<SimulationCoordinator>();
            coordinator.Configure(state);

            var healthGo = new GameObject("Health_WavePlayTest");
            healthGo.transform.position = new Vector3(999f, 999f, 0f);
            spawnedObjects.Add(healthGo);
            var health = healthGo.AddComponent<HealthDamageService>();
            health.Configure(100, 100);
            lifecycle.RegisterResettable(health);
            coordinator.RegisterCombat(health);

            RunFeatureFlags flags = RunFeatureFlags.CreateRuntimeInstance(bossModeEnabled: bossModeEnabled);
            spawnedObjects.Add(flags);
            WaveDirectorConfigSO waveCfg = WaveDirectorConfigSO.CreateRuntimeDefault();
            spawnedObjects.Add(waveCfg);

            var directorGo = new GameObject("WaveDirector_PlayTest");
            spawnedObjects.Add(directorGo);
            var director = directorGo.AddComponent<WaveDirector>();
            director.Configure(waveCfg, flags, pool, coordinator, state, lifecycle, arena, playerGo.transform, null, health);

            var steeringGo = new GameObject("EnemySteering_PlayTest");
            spawnedObjects.Add(steeringGo);
            var steering = steeringGo.AddComponent<EnemySteering2D>();
            steering.Configure(pool, coordinator, state, lifecycle, arena, playerGo.transform);

            return new WaveHarness
            {
                PoolService = pool,
                Lifecycle = lifecycle,
                StateManager = state,
                Coordinator = coordinator,
                HealthService = health,
                Director = director,
                Steering = steering,
                PlayerTransform = playerGo.transform
            };
        }

        private EnemyConfigSO CreateEnemyConfig(EnemyType type, float hp, float speed, bool priority)
        {
            EnemyConfigSO cfg = EnemyConfigSO.CreateRuntimeInstance(type, hp, speed, 10, 3, priority);
            spawnedObjects.Add(cfg);
            return cfg;
        }

        private void HandleEnemyKilled(EnemyKilledEvent evt) => enemyKilledCount++;
        private void HandleVictory() => victoryCount++;
        private void HandleBossTelegraph(BossTelegraphStateEvent evt) => telegraphEventsCount++;
        private void HandlePlayerDamaged(PlayerDamagedEvent evt) => lastDamageWasTelegraphedBossHit = evt.IsTelegraphedBossHit;
    }
}
