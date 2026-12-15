using System.Collections;
using System.Collections.Generic;
using LastSpark.Core.Health;
using LastSpark.Core.Simulation;
using LastSpark.Core.State;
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

namespace Game.Tests.PlayMode.Health
{
    /// <summary>
    /// PlayMode integration suite for Story 3-2 (<c>TR-health-002</c>, <c>ADR-0001</c>, <c>ADR-0002</c>, <c>ADR-0006</c>):
    /// single-hit-per-physics-step contact guard, <see cref="SimulationCoordinator"/> deterministic tick order
    /// (<c>Steering -&gt; Physics2D.SyncTransforms() -&gt; Combat -&gt; Wave -&gt; XP -&gt; Surge</c>) with <c>0 B</c> GC,
    /// and <see cref="HealthDamageService.ApplyEnemyDamage(PooledEnemy, float, float, float, float, Vector2)"/>
    /// returning <see cref="DamageResult"/> with knockback and single-<see cref="GameEventBus.OnEnemyKilled"/> emission.
    /// </summary>
    public sealed class CombatContactAndKillTests
    {
        private readonly List<Object> spawnedObjects = new List<Object>();
        private readonly List<string> executionOrderLog = new List<string>(8);

        private int observedPlayerDamagedCount;
        private int observedHpChangedCount;
        private int observedEnemyKilledCount;
        private EnemyKilledEvent lastEnemyKilled;

        private sealed class OrderedStageProbe : ISteeringTickable, IWaveTickable, IXpTickable, ISurgeTickable
        {
            private readonly List<string> orderLog;
            private readonly PooledEnemy enemyToMoveIntoPlayer;
            private readonly Vector3 targetPosition;

            public int SteeringCount { get; private set; }
            public int WaveCount { get; private set; }
            public int XpCount { get; private set; }
            public int SurgeCount { get; private set; }
            public float LastDeltaTime { get; private set; }

            public OrderedStageProbe(
                List<string> log,
                PooledEnemy enemyToSteer = null,
                Vector3 steerTargetPosition = default)
            {
                orderLog = log;
                enemyToMoveIntoPlayer = enemyToSteer;
                targetPosition = steerTargetPosition;
            }

            public void TickSteering(float dt)
            {
                SteeringCount++;
                LastDeltaTime = dt;
                orderLog?.Add("Steering");

                if (enemyToMoveIntoPlayer != null)
                {
                    // Kinematic move without calling Physics2D.SyncTransforms(); SimulationCoordinator
                    // must perform the single SyncTransforms() immediately afterward before Combat.
                    enemyToMoveIntoPlayer.transform.position = targetPosition;
                }
            }

            public void TickWave(float dt)
            {
                WaveCount++;
                LastDeltaTime = dt;
                orderLog?.Add("Wave");
            }

            public void TickXp(float dt)
            {
                XpCount++;
                LastDeltaTime = dt;
                orderLog?.Add("XP");
            }

            public void TickSurge(float dt)
            {
                SurgeCount++;
                LastDeltaTime = dt;
                orderLog?.Add("Surge");
            }
        }

        private sealed class ZeroAllocStageProbe : ISteeringTickable, IWaveTickable, IXpTickable, ISurgeTickable
        {
            public int TotalTicks { get; private set; }

            public void TickSteering(float dt) => TotalTicks++;
            public void TickWave(float dt) => TotalTicks++;
            public void TickXp(float dt) => TotalTicks++;
            public void TickSurge(float dt) => TotalTicks++;
        }

        private sealed class CombatOrderProbe : ICombatTickable
        {
            private readonly List<string> orderLog;
            private readonly HealthDamageService healthService;

            public int CombatCount { get; private set; }

            public CombatOrderProbe(List<string> log, HealthDamageService service)
            {
                orderLog = log;
                healthService = service;
            }

            public void TickCombat(float dt)
            {
                CombatCount++;
                orderLog?.Add("Combat");
                healthService?.TickCombat(dt);
            }
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            GameEventBus.ResetStaticState();
            Time.timeScale = 1f;
            executionOrderLog.Clear();
            observedPlayerDamagedCount = 0;
            observedHpChangedCount = 0;
            observedEnemyKilledCount = 0;
            lastEnemyKilled = default;

            for (int i = spawnedObjects.Count - 1; i >= 0; i--)
            {
                if (spawnedObjects[i] != null)
                {
                    Object.Destroy(spawnedObjects[i]);
                }
            }

            spawnedObjects.Clear();
            yield return null;
        }

        /// <summary>
        /// AC-1: Verifies that when 3 live Bats overlap the player contact trigger in the same physics step,
        /// only the first contact reduces HP (<c>100 -&gt; 100 - batDamage</c>) and triggers
        /// <c>0.45s</c> <c>Invulnerable_Hit</c>, blocking contacts 2 and 3.
        /// </summary>
        [UnityTest]
        public IEnumerator ProcessContacts_ThreeOverlappingBatsInSameStep_OnlyFirstDealsDamageAndStartsIFrames()
        {
            // Arrange
            ObjectPoolService poolService = CreateInitializedPoolService();
            CreatePlayerWithHealth(
                maxHp: 100,
                initialHp: 100,
                poolService: poolService,
                out GameObject player,
                out HealthDamageService healthService);

            EnemyConfigSO batConfig = CreateEnemyConfig(EnemyType.Bat, maxHp: 18f, contactDamage: 10, xpValue: 2);
            PooledEnemy bat1 = poolService.AcquireEnemy(batConfig, Vector2.zero);
            PooledEnemy bat2 = poolService.AcquireEnemy(batConfig, new Vector2(0.05f, 0f));
            PooledEnemy bat3 = poolService.AcquireEnemy(batConfig, new Vector2(-0.05f, 0f));
            Assert.IsNotNull(bat1);
            Assert.IsNotNull(bat2);
            Assert.IsNotNull(bat3);

            GameEventBus.OnPlayerDamaged += HandlePlayerDamaged;
            yield return null;
            Physics2D.SyncTransforms();

            // Act
            bool firstApplied = healthService.ProcessContacts();
            int firstOverlapCount = healthService.LastOverlapHitCount;
            bool secondApplied = healthService.ProcessContacts();

            // Assert
            Assert.IsTrue(firstApplied, "First overlapping Bat contact must inflict damage.");
            Assert.IsFalse(secondApplied, "Subsequent contact check in the same step must be blocked by i-frames.");
            Assert.GreaterOrEqual(firstOverlapCount, 3,
                "All 3 overlapping Bats must be present in the OverlapCircle scratch query.");
            Assert.AreEqual(0, healthService.LastOverlapHitCount,
                "Blocked invulnerable step must skip overlap queries cleanly.");
            Assert.AreEqual(90, healthService.CurrentHp,
                "Only the first Bat's ContactDamage (10) may apply to the player.");
            Assert.AreEqual(HealthDamageService.DefaultIFrameDuration, healthService.InvulnTimer, 0.0001f);
            Assert.IsTrue(healthService.IsInvulnerable);
            Assert.AreEqual(1, observedPlayerDamagedCount,
                "Only 1 PlayerDamagedEvent may be emitted across the 3 simultaneous Bat contacts.");
            Assert.AreEqual(Vector3.zero, player.transform.position);
        }

        /// <summary>
        /// AC-1 Edge Case: Verifies simultaneous Boss and regular Bat overlap applies only one contact hit
        /// and activates <c>0.45s</c> i-frames.
        /// </summary>
        [UnityTest]
        public IEnumerator ProcessContacts_SimultaneousBossAndRegularBatOverlap_AppliesOnlySingleContact()
        {
            // Arrange
            ObjectPoolService poolService = CreateInitializedPoolService();
            CreatePlayerWithHealth(
                maxHp: 100,
                initialHp: 100,
                poolService: poolService,
                out GameObject _,
                out HealthDamageService healthService);

            EnemyConfigSO bossConfig = CreateEnemyConfig(
                EnemyType.LordOfShadows,
                maxHp: 600f,
                contactDamage: 40,
                xpValue: 50,
                isPriority: true);
            EnemyConfigSO batConfig = CreateEnemyConfig(
                EnemyType.Bat,
                maxHp: 18f,
                contactDamage: 10,
                xpValue: 2,
                isPriority: false);

            PooledEnemy boss = poolService.AcquireEnemy(bossConfig, Vector2.zero);
            PooledEnemy bat = poolService.AcquireEnemy(batConfig, new Vector2(0.04f, 0f));
            Assert.IsNotNull(boss);
            Assert.IsNotNull(bat);
            Assert.IsFalse(boss.IsTelegraphedBossContact);

            GameEventBus.OnPlayerDamaged += HandlePlayerDamaged;
            yield return null;
            Physics2D.SyncTransforms();

            // Act
            bool applied = healthService.ProcessContacts();

            // Assert: either Boss passive contact (capped at 25 -> 75 HP) or Bat (10 -> 90 HP), never both (65 HP)
            Assert.IsTrue(applied);
            Assert.AreEqual(1, observedPlayerDamagedCount);
            Assert.AreEqual(HealthDamageService.DefaultIFrameDuration, healthService.InvulnTimer, 0.0001f);
            Assert.IsTrue(
                healthService.CurrentHp == 75 || healthService.CurrentHp == 90,
                $"Expected either single Boss passive contact (75 HP) or single Bat contact (90 HP), got {healthService.CurrentHp}.");
        }

        /// <summary>
        /// AC-2: Verifies <see cref="SimulationCoordinator"/> executes
        /// <c>Steering -&gt; Physics2D.SyncTransforms() -&gt; Combat -&gt; Wave -&gt; XP -&gt; Surge</c>
        /// in exact order when <see cref="RunStateManager.IsPlaying"/> is <c>true</c>, and detects a
        /// kinematically steered <see cref="PooledEnemy"/> on the same frame even with <c>autoSyncTransforms == false</c>.
        /// </summary>
        [UnityTest]
        public IEnumerator SimulationCoordinator_WhenPlaying_ExecutesStrictOrderAndDetectsSteeredEnemySameFrame()
        {
            // Arrange
            Assert.IsFalse(Physics2D.autoSyncTransforms,
                "ADR-0001 requires Physics2DSettings.m_AutoSyncTransforms == 0 so SimulationCoordinator owns SyncTransforms.");

            ObjectPoolService poolService = CreateInitializedPoolService();
            CreatePlayerWithHealth(
                maxHp: 100,
                initialHp: 100,
                poolService: poolService,
                out GameObject player,
                out HealthDamageService healthService);

            RunStateManager stateManager = CreateRunStateManager(player.GetComponent<PlayerMovement>(), startPlaying: true);
            SimulationCoordinator coordinator = CreateCoordinator(stateManager);

            EnemyConfigSO batConfig = CreateEnemyConfig(EnemyType.Bat, maxHp: 18f, contactDamage: 10, xpValue: 2);
            PooledEnemy distantBat = poolService.AcquireEnemy(batConfig, new Vector2(20f, 0f));
            Assert.IsNotNull(distantBat);

            yield return null;
            // Sync once while Bat is far away at (20, 0) so Box2D broadphase does not yet overlap Player at (0, 0).
            Physics2D.SyncTransforms();

            executionOrderLog.Clear();
            var stageProbe = new OrderedStageProbe(executionOrderLog, distantBat, Vector3.zero);
            var combatProbe = new CombatOrderProbe(executionOrderLog, healthService);

            coordinator.RegisterSteering(stageProbe);
            coordinator.RegisterCombat(combatProbe);
            coordinator.RegisterWave(stageProbe);
            coordinator.RegisterXp(stageProbe);
            coordinator.RegisterSurge(stageProbe);
            coordinator.OnAfterSyncTransforms += HandleLogSyncTransforms;

            // Act: pass oversized dt (0.25s) to also verify 0.05s timestep clamping.
            bool stepped = coordinator.StepSimulation(0.25f);

            // Assert
            Assert.IsTrue(stepped);
            Assert.AreEqual(SimulationCoordinator.MaxDeltaTime, stageProbe.LastDeltaTime, 0.0001f);
            CollectionAssert.AreEqual(
                new[] { "Steering", "SyncTransforms", "Combat", "Wave", "XP", "Surge" },
                executionOrderLog);
            Assert.AreEqual(90, healthService.CurrentHp,
                "Bat moved kinematically into Player hitbox during Steering must be detected on the same frame after SyncTransforms().");
        }

        /// <summary>
        /// AC-2 Edge Case: Verifies <see cref="SimulationCoordinator"/> skips all simulation ticks and
        /// <see cref="Physics2D.SyncTransforms"/> cleanly when <see cref="RunStateManager.IsPlaying"/> is <c>false</c>.
        /// </summary>
        [UnityTest]
        public IEnumerator SimulationCoordinator_WhenNotPlaying_SkipsAllTicksAndSyncTransforms()
        {
            // Arrange
            ObjectPoolService poolService = CreateInitializedPoolService();
            CreatePlayerWithHealth(
                maxHp: 100,
                initialHp: 100,
                poolService: poolService,
                out GameObject player,
                out HealthDamageService healthService);

            RunStateManager stateManager = CreateRunStateManager(player.GetComponent<PlayerMovement>(), startPlaying: true);
            SimulationCoordinator coordinator = CreateCoordinator(stateManager);

            EnemyConfigSO batConfig = CreateEnemyConfig(EnemyType.Bat, maxHp: 18f, contactDamage: 10, xpValue: 2);
            PooledEnemy overlappingBat = poolService.AcquireEnemy(batConfig, Vector2.zero);
            Assert.IsNotNull(overlappingBat);

            executionOrderLog.Clear();
            var stageProbe = new OrderedStageProbe(executionOrderLog);
            var combatProbe = new CombatOrderProbe(executionOrderLog, healthService);

            coordinator.RegisterSteering(stageProbe);
            coordinator.RegisterCombat(combatProbe);
            coordinator.RegisterWave(stageProbe);
            coordinator.RegisterXp(stageProbe);
            coordinator.RegisterSurge(stageProbe);
            coordinator.OnAfterSyncTransforms += HandleLogSyncTransforms;

            stateManager.TogglePause();
            Assert.IsFalse(stateManager.IsPlaying);

            // Act: both manual StepSimulation and frame Update while paused
            bool stepped = coordinator.StepSimulation(0.016f);
            yield return null;

            // Assert
            Assert.IsFalse(stepped);
            Assert.AreEqual(0, executionOrderLog.Count);
            Assert.AreEqual(0, stageProbe.SteeringCount);
            Assert.AreEqual(0, combatProbe.CombatCount);
            Assert.AreEqual(0, stageProbe.WaveCount);
            Assert.AreEqual(0, stageProbe.XpCount);
            Assert.AreEqual(0, stageProbe.SurgeCount);
            Assert.AreEqual(100, healthService.CurrentHp);
        }

        /// <summary>
        /// AC-2 GC Guardrail: Verifies steady-state <see cref="SimulationCoordinator.StepSimulation(float)"/>
        /// and <see cref="HealthDamageService.ProcessContacts"/> incur <c>0 B</c> managed heap allocation.
        /// </summary>
        [UnityTest]
        public IEnumerator SimulationCoordinator_StepSimulationWithContactHit_AllocatesZeroBytes()
        {
            // Arrange
            ObjectPoolService poolService = CreateInitializedPoolService();
            CreatePlayerWithHealth(
                maxHp: 100,
                initialHp: 100,
                poolService: poolService,
                out GameObject player,
                out HealthDamageService healthService);

            RunStateManager stateManager = CreateRunStateManager(player.GetComponent<PlayerMovement>(), startPlaying: true);
            SimulationCoordinator coordinator = CreateCoordinator(stateManager);
            coordinator.enabled = false;

            EnemyConfigSO batConfig = CreateEnemyConfig(EnemyType.Bat, maxHp: 18f, contactDamage: 10, xpValue: 2);
            PooledEnemy overlappingBat = poolService.AcquireEnemy(batConfig, Vector2.zero);
            Assert.IsNotNull(overlappingBat);

            var zeroAllocProbe = new ZeroAllocStageProbe();
            coordinator.RegisterSteering(zeroAllocProbe);
            coordinator.RegisterCombat(healthService);
            coordinator.RegisterWave(zeroAllocProbe);
            coordinator.RegisterXp(zeroAllocProbe);
            coordinator.RegisterSurge(zeroAllocProbe);

            GameEventBus.OnPlayerDamaged += HandlePlayerDamaged;
            GameEventBus.OnHpChanged += HandleHpChanged;

            yield return null;

            TestDelegate stepAction = () => coordinator.StepSimulation(0.016f);

            // Warm up all execution paths (Steering, SyncTransforms, OverlapCircle, ApplyPlayerHit, events).
            stepAction.Invoke();
            healthService.Configure(targetMaxHp: 100, initialHp: 100);
            stepAction.Invoke();
            healthService.Configure(targetMaxHp: 100, initialHp: 100);
            observedPlayerDamagedCount = 0;
            observedHpChangedCount = 0;

            // Act & Assert
            Assert.That(stepAction, Is.Not.AllocatingGCMemory());

            Assert.AreEqual(90, healthService.CurrentHp);
            Assert.AreEqual(1, observedPlayerDamagedCount);
            Assert.AreEqual(1, observedHpChangedCount);
            Assert.Greater(zeroAllocProbe.TotalTicks, 0);
        }

        /// <summary>
        /// AC-3: Verifies an enemy at <c>30</c> HP struck twice in the same frame
        /// (<c>weaponBaseDamage = 20</c>, <c>playerDamageBonus = 0.25</c>, <c>surgeDamageBonus = 0.50</c>, <c>critMultiplier = 1.0</c>)
        /// takes <c>35</c> damage on hit 1, receives knockback, emits <see cref="GameEventBus.OnEnemyKilled"/> once,
        /// releases cleanly to the pool, and blocks hit 2 with <see cref="DamageResult.Zero"/> (<c>0</c> duplicate kills).
        /// </summary>
        [UnityTest]
        public IEnumerator ApplyEnemyDamage_SimultaneousTwoHitsOn30HpEnemy_FirstKillsWith35DamageSecondBlocked()
        {
            // Arrange
            ObjectPoolService poolService = CreateInitializedPoolService();
            CreatePlayerWithHealth(
                maxHp: 100,
                initialHp: 100,
                poolService: poolService,
                out GameObject _,
                out HealthDamageService healthService);

            EnemyConfigSO skeletonConfig = CreateEnemyConfig(EnemyType.Skeleton, maxHp: 30f, contactDamage: 12, xpValue: 5);
            PooledEnemy enemy = poolService.AcquireEnemy(skeletonConfig, new Vector2(2f, 1f));
            Assert.IsNotNull(enemy);

            GameEventBus.OnEnemyKilled += HandleEnemyKilled;
            yield return null;

            // Act
            DamageResult firstResult = healthService.ApplyEnemyDamage(
                enemy,
                weaponBaseDamage: 20f,
                playerDamageBonus: 0.25f,
                surgeDamageBonus: 0.50f,
                critMultiplier: 1.0f,
                knockbackImpulse: new Vector2(0.5f, 0f));

            DamageResult secondResult = healthService.ApplyEnemyDamage(
                enemy,
                weaponBaseDamage: 20f,
                playerDamageBonus: 0.25f,
                surgeDamageBonus: 0.50f,
                critMultiplier: 1.0f,
                knockbackImpulse: new Vector2(0.5f, 0f));

            // Assert
            Assert.AreEqual(new DamageResult(35, true), firstResult);
            Assert.AreEqual(35, firstResult.ActualDamage);
            Assert.IsTrue(firstResult.Killed);

            Assert.AreEqual(DamageResult.Zero, secondResult);
            Assert.AreEqual(0, secondResult.ActualDamage);
            Assert.IsFalse(secondResult.Killed);

            Assert.AreEqual(1, observedEnemyKilledCount,
                "OnEnemyKilled must be emitted exactly once across simultaneous killing hits.");
            Assert.AreEqual(EnemyType.Skeleton, lastEnemyKilled.Type);
            Assert.AreEqual(5, lastEnemyKilled.XpValue);
            Assert.AreEqual(2.5f, lastEnemyKilled.Position.x, 0.0001f);
            Assert.AreEqual(1.0f, lastEnemyKilled.Position.y, 0.0001f);
            Assert.IsTrue(enemy.IsPooled, "Killed enemy must be released back to ObjectPoolService.");
            Assert.IsFalse(enemy.gameObject.activeSelf);
            Assert.AreEqual(0, poolService.ActiveEnemyCount);
        }

        /// <summary>
        /// AC-3 Edge Case: Verifies exact-lethal damage (<c>30</c> on <c>30</c> HP) marks <c>isDead</c>,
        /// returns <c>DamageResult(30, true)</c>, and prevents a second hit (even when pool release is omitted).
        /// </summary>
        [UnityTest]
        public IEnumerator ApplyEnemyDamage_ExactLethal30On30Hp_MarksDeadAndBlocksDuplicateKillEvent()
        {
            // Arrange
            ObjectPoolService poolService = CreateInitializedPoolService();
            // Intentionally wire poolService = null on HealthDamageService to isolate the isDead guard before release.
            CreatePlayerWithHealth(
                maxHp: 100,
                initialHp: 100,
                poolService: null,
                out GameObject _,
                out HealthDamageService healthService);

            EnemyConfigSO skeletonConfig = CreateEnemyConfig(EnemyType.Skeleton, maxHp: 30f, contactDamage: 12, xpValue: 4);
            PooledEnemy enemy = poolService.AcquireEnemy(skeletonConfig, new Vector2(-3f, 2f));
            Assert.IsNotNull(enemy);

            GameEventBus.OnEnemyKilled += HandleEnemyKilled;
            yield return null;

            // Act
            DamageResult exactKill = healthService.ApplyEnemyDamage(
                enemy,
                weaponBaseDamage: 30f,
                playerDamageBonus: 0f,
                surgeDamageBonus: 0f,
                critMultiplier: 1.0f,
                knockbackImpulse: new Vector2(-0.25f, 0.25f));

            DamageResult followUp = healthService.ApplyEnemyDamage(
                enemy,
                weaponBaseDamage: 30f,
                playerDamageBonus: 0f,
                surgeDamageBonus: 0f,
                critMultiplier: 1.0f,
                knockbackImpulse: new Vector2(-0.25f, 0.25f));

            // Assert
            Assert.AreEqual(new DamageResult(30, true), exactKill);
            Assert.AreEqual(DamageResult.Zero, followUp);
            Assert.IsTrue(enemy.IsDead);
            Assert.AreEqual(0f, enemy.CurrentHp, 0.0001f);
            Assert.AreEqual(1, observedEnemyKilledCount);
            Assert.AreEqual(-3.25f, lastEnemyKilled.Position.x, 0.0001f);
            Assert.AreEqual(2.25f, lastEnemyKilled.Position.y, 0.0001f);
        }

        /// <summary>
        /// AC-3 EntityId Contract &amp; GC Check: Verifies <see cref="HealthDamageService.ApplyEnemyDamage(EntityId, float, float, float, float, Vector2)"/>
        /// resolves pooled enemies by Unity 6.6 <see cref="EntityId"/>, blocks duplicate kills, and incurs <c>0 B</c> GC.
        /// </summary>
        [UnityTest]
        public IEnumerator ApplyEnemyDamage_ByEntityId_ResolvesPooledEnemyAndAllocatesZeroBytes()
        {
            // Arrange
            ObjectPoolService poolService = CreateInitializedPoolService();
            CreatePlayerWithHealth(
                maxHp: 100,
                initialHp: 100,
                poolService: poolService,
                out GameObject _,
                out HealthDamageService healthService);

            EnemyConfigSO batConfig = CreateEnemyConfig(EnemyType.Bat, maxHp: 30f, contactDamage: 10, xpValue: 2);
            PooledEnemy warmupEnemy = poolService.AcquireEnemy(batConfig, new Vector2(1f, 1f));
            PooledEnemy measuredEnemy = poolService.AcquireEnemy(batConfig, new Vector2(4f, -2f));
            EntityId warmupId = warmupEnemy.gameObject.GetEntityId();
            EntityId measuredId = measuredEnemy.gameObject.GetEntityId();

            GameEventBus.OnEnemyKilled += HandleEnemyKilled;
            yield return null;

            EntityId currentTargetId = warmupId;
            DamageResult firstResult = default;
            DamageResult secondResult = default;
            TestDelegate applyAndDuplicate = () =>
            {
                firstResult = healthService.ApplyEnemyDamage(
                    currentTargetId,
                    weaponBaseDamage: 20f,
                    playerDamageBonus: 0.25f,
                    surgeDamageBonus: 0.50f,
                    critMultiplier: 1.0f,
                    knockbackImpulse: new Vector2(0.5f, 0f));

                secondResult = healthService.ApplyEnemyDamage(
                    currentTargetId,
                    weaponBaseDamage: 20f,
                    playerDamageBonus: 0.25f,
                    surgeDamageBonus: 0.50f,
                    critMultiplier: 1.0f,
                    knockbackImpulse: new Vector2(0.5f, 0f));
            };

            Recorder gcRecorder = Recorder.Get("GC.Alloc");
            gcRecorder.FilterToCurrentThread();

            // Warm up the exact delegate + EntityId index + kill/release + Profiler Recorder on warmupId.
            gcRecorder.enabled = true;
            try
            {
                applyAndDuplicate.Invoke();
            }
            finally
            {
                gcRecorder.enabled = false;
            }

            Assert.AreEqual(new DamageResult(35, true), firstResult);
            Assert.AreEqual(DamageResult.Zero, secondResult);
            observedEnemyKilledCount = 0;

            yield return null;

            // Act & Assert: 0 B GC across kill + duplicate-hit block on measuredId (main thread Recorder check)
            currentTargetId = measuredId;
            firstResult = default;
            secondResult = default;

            gcRecorder.enabled = true;
            try
            {
                applyAndDuplicate.Invoke();
            }
            finally
            {
                gcRecorder.enabled = false;
            }

            int mainThreadAllocSamples = gcRecorder.sampleBlockCount;
            Assert.AreEqual(0, mainThreadAllocSamples,
                $"Expected 0 main-thread GC.Alloc blocks during ApplyEnemyDamage(EntityId), observed {mainThreadAllocSamples}.");

            Assert.AreEqual(new DamageResult(35, true), firstResult);
            Assert.AreEqual(DamageResult.Zero, secondResult);
            Assert.AreEqual(1, observedEnemyKilledCount);
        }

        private ObjectPoolService CreateInitializedPoolService()
        {
            var poolHost = new GameObject("ObjectPoolService_CombatTest");
            spawnedObjects.Add(poolHost);
            poolHost.SetActive(false);

            PoolConfigSO poolConfig = PoolConfigSO.CreateRuntimeInstance(
                enemies: 16,
                eliteReserved: 2,
                projectiles: 8,
                gems: 8,
                vfx: 4,
                ratio: 1.0f);
            spawnedObjects.Add(poolConfig);

            var poolService = poolHost.AddComponent<ObjectPoolService>();
            poolService.Configure(poolConfig);
            poolHost.SetActive(true);
            return poolService;
        }

        private void CreatePlayerWithHealth(
            int maxHp,
            int initialHp,
            ObjectPoolService poolService,
            out GameObject player,
            out HealthDamageService healthService)
        {
            player = new GameObject("Player_CombatTest");
            spawnedObjects.Add(player);
            player.transform.position = Vector3.zero;

            var movement = player.AddComponent<PlayerMovement>();
            movement.EnsurePhysicsConfigured();

            var triggerHost = new GameObject("PlayerContactTrigger");
            spawnedObjects.Add(triggerHost);
            triggerHost.transform.SetParent(player.transform, false);
            var triggerCollider = triggerHost.AddComponent<CircleCollider2D>();
            triggerCollider.isTrigger = true;
            triggerCollider.radius = HealthDamageService.DefaultContactRadius;

            healthService = player.AddComponent<HealthDamageService>();
            healthService.Configure(targetMaxHp: maxHp, initialHp: initialHp);
            healthService.ConfigureCombat(
                player.transform,
                triggerCollider,
                HealthDamageService.DefaultContactRadius,
                poolService);
        }

        private RunStateManager CreateRunStateManager(PlayerMovement movement, bool startPlaying)
        {
            var host = new GameObject("RunStateManager_CombatTest");
            spawnedObjects.Add(host);
            var manager = host.AddComponent<RunStateManager>();
            manager.Configure(movement);

            if (startPlaying)
            {
                manager.StartPlaying();
            }

            return manager;
        }

        private SimulationCoordinator CreateCoordinator(RunStateManager stateManager)
        {
            var host = new GameObject("SimulationCoordinator_CombatTest");
            spawnedObjects.Add(host);
            var coordinator = host.AddComponent<SimulationCoordinator>();
            coordinator.Configure(stateManager);
            return coordinator;
        }

        private EnemyConfigSO CreateEnemyConfig(
            EnemyType type,
            float maxHp,
            int contactDamage,
            int xpValue,
            bool isPriority = false)
        {
            EnemyConfigSO cfg = EnemyConfigSO.CreateRuntimeInstance(
                type,
                hp: maxHp,
                speed: 4.2f,
                damage: contactDamage,
                xp: xpValue,
                priority: isPriority);
            spawnedObjects.Add(cfg);
            return cfg;
        }

        private void HandleLogSyncTransforms()
        {
            executionOrderLog.Add("SyncTransforms");
        }

        private void HandlePlayerDamaged(PlayerDamagedEvent evt)
        {
            observedPlayerDamagedCount++;
        }

        private void HandleHpChanged(HpChangedEvent evt)
        {
            observedHpChangedCount++;
        }

        private void HandleEnemyKilled(EnemyKilledEvent evt)
        {
            observedEnemyKilledCount++;
            lastEnemyKilled = evt;
        }
    }
}
