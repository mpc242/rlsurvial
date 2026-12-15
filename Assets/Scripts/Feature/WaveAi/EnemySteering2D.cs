using LastSpark.Core.Lifecycle;
using LastSpark.Core.Simulation;
using LastSpark.Core.State;
using LastSpark.Foundation.Events;
using LastSpark.Foundation.Movement;
using LastSpark.Foundation.Pooling;
using UnityEngine;
using Object = UnityEngine.Object;

namespace LastSpark.Feature.WaveAi
{
    /// <summary>
    /// Kinematic <c>ISteeringTickable</c> steering all <c>120</c> active enemies via <see cref="SpatialHashGrid2D"/>
    /// soft separation (<c>&lt;= 6</c> neighbors, zero NavMesh/enemy-enemy Box2D, <c>0 B/frame</c> GC)
    /// prior to <see cref="SimulationCoordinator"/>'s single <c>Physics2D.SyncTransforms()</c>, plus
    /// stray regular despawn (<c>&gt; 24.0u</c>, zero <c>OnEnemyKilled</c>) and Elite reposition (<c>&gt; 26.0u</c>)
    /// (<c>Story 7-2</c>, <c>TR-wave-ai-002</c>, <c>ADR-0001</c>, <c>ADR-0002</c>).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EnemySteering2D : MonoBehaviour, ISteeringTickable, IRunLifecycleResettable
    {
        /// <summary>Regular enemy despawn distance threshold in world units (<c>24.0u</c>).</summary>
        public const float DefaultStrayDespawnDistance = 24.0f;

        /// <summary>Priority Elite reposition threshold in world units (<c>26.0u</c>).</summary>
        public const float DefaultEliteRepositionDistance = 26.0f;

        /// <summary>Maximum nearby enemies sampled for soft separation per enemy (<c>6</c>).</summary>
        public const int DefaultMaxSeparationNeighbors = 6;

        [Header("Steering Tuning")]
        [SerializeField, Min(0.1f)]
        private float separationRadius = 0.9f;

        [SerializeField, Min(0f)]
        private float separationStrength = 1.6f;

        [SerializeField, Min(1f)]
        private float strayDespawnDistance = DefaultStrayDespawnDistance;

        [SerializeField, Min(1f)]
        private float eliteRepositionDistance = DefaultEliteRepositionDistance;

        [Header("Dependencies")]
        [SerializeField]
        private ObjectPoolService poolService;

        [SerializeField]
        private SimulationCoordinator simulationCoordinator;

        [SerializeField]
        private RunStateManager runStateManager;

        [SerializeField]
        private RunLifecycleController runLifecycleController;

        [SerializeField]
        private ArenaBounds arenaBounds;

        [SerializeField]
        private Transform playerTransform;

        [SerializeField]
        private WaveDirector waveDirector;

        private readonly PooledEnemy[] activeEnemyBuffer = new PooledEnemy[PoolConfigSO.DefaultMaxActiveEnemies];
        private readonly Vector2[] activePositionBuffer = new Vector2[PoolConfigSO.DefaultMaxActiveEnemies];
        private readonly SpatialHashGrid2D spatialGrid = new SpatialHashGrid2D(PoolConfigSO.DefaultMaxActiveEnemies);

        private SimulationCoordinator registeredCoordinator;
        private RunLifecycleController registeredLifecycleController;
        private int lastSteeredCount;
        private int lastStrayDespawnCount;
        private int lastEliteRepositionCount;
        private int lastMaxNeighborsChecked;

        /// <summary>Active enemy count processed in the last <see cref="TickSteering"/> frame.</summary>
        public int LastSteeredCount => lastSteeredCount;

        /// <summary>Cumulative stray regular enemies released back to pool without <c>OnEnemyKilled</c>.</summary>
        public int LastStrayDespawnCount => lastStrayDespawnCount;

        /// <summary>Cumulative priority Elites repositioned onto the spawn ring when stray.</summary>
        public int LastEliteRepositionCount => lastEliteRepositionCount;

        /// <summary>Peak separation neighbor checks sampled by <see cref="SpatialHashGrid2D"/> in the last frame.</summary>
        public int LastMaxNeighborsChecked => lastMaxNeighborsChecked;

        private void Awake()
        {
            ResolveDependencies();
        }

        private void OnEnable()
        {
            ResolveDependencies();
            SyncCoordinatorRegistration(true);
            SyncLifecycleRegistration(true);
        }

        private void OnDisable()
        {
            SyncCoordinatorRegistration(false);
            SyncLifecycleRegistration(false);
        }

        private void OnDestroy()
        {
            SyncCoordinatorRegistration(false);
            SyncLifecycleRegistration(false);
        }

        /// <summary>Explicitly wires dependencies for deterministic headless PlayMode setups.</summary>
        public void Configure(
            ObjectPoolService targetPoolService = null,
            SimulationCoordinator targetCoordinator = null,
            RunStateManager targetRunStateManager = null,
            RunLifecycleController targetLifecycleController = null,
            ArenaBounds targetArenaBounds = null,
            Transform targetPlayerTransform = null)
        {
            if (targetPoolService != null)
            {
                poolService = targetPoolService;
            }

            if (targetCoordinator != null)
            {
                simulationCoordinator = targetCoordinator;
            }

            if (targetRunStateManager != null)
            {
                runStateManager = targetRunStateManager;
            }

            if (targetLifecycleController != null)
            {
                runLifecycleController = targetLifecycleController;
            }

            if (targetArenaBounds != null)
            {
                arenaBounds = targetArenaBounds;
            }

            if (targetPlayerTransform != null)
            {
                playerTransform = targetPlayerTransform;
            }

            SyncCoordinatorRegistration(isActiveAndEnabled);
            SyncLifecycleRegistration(isActiveAndEnabled);
        }

        /// <inheritdoc />
        public void OnRunReset()
        {
            spatialGrid.Clear();
            lastSteeredCount = 0;
            lastStrayDespawnCount = 0;
            lastEliteRepositionCount = 0;
            lastMaxNeighborsChecked = 0;
        }

        /// <inheritdoc />
        public void TickSteering(float dt)
        {
            if (Time.timeScale <= 0f || (runStateManager != null && !runStateManager.IsPlaying))
            {
                return;
            }

            if (dt <= 0f || float.IsNaN(dt) || float.IsInfinity(dt))
            {
                return;
            }

            if (poolService == null || !poolService.IsInitialized)
            {
                return;
            }

            Vector2 playerPos = ResolvePlayerPosition();
            GetArenaHalfExtents(out float halfW, out float halfH);

            // Pass 1: Stray cleanup (>24u despawn for regular enemies with 0 OnEnemyKilled; >26u reposition for Elites)
            int activeCount = poolService.GetActiveEnemiesNonAlloc(activeEnemyBuffer);
            float despawnDistSqr = strayDespawnDistance * strayDespawnDistance;
            float eliteRepositionSqr = eliteRepositionDistance * eliteRepositionDistance;
            bool releasedAny = false;

            for (int i = 0; i < activeCount; i++)
            {
                PooledEnemy enemy = activeEnemyBuffer[i];
                if (enemy == null || enemy.IsPooled || enemy.IsDead)
                {
                    continue;
                }

                Vector3 pos3 = enemy.transform.position;
                Vector2 pos2 = new Vector2(pos3.x, pos3.y);
                float distSqr = (pos2 - playerPos).sqrMagnitude;

                bool isNonBossPriority = enemy.EnemyType == EnemyType.ElitePumpkinLord ||
                    (enemy.IsPriority && enemy.EnemyType != EnemyType.LordOfShadows);
                if (isNonBossPriority)
                {
                    if (distSqr > eliteRepositionSqr &&
                        WaveDirector.TrySampleValidSpawnPosition(
                            playerPos,
                            halfW,
                            halfH,
                            WaveDirectorConfigSO.DefaultArenaMargin,
                            WaveDirectorConfigSO.DefaultSpawnRingMinRadius,
                            WaveDirectorConfigSO.DefaultSpawnRingMaxRadius,
                            WaveDirectorConfigSO.DefaultMinSafeSpawnDistance,
                            out Vector2 relocatedPos))
                    {
                        enemy.SetSteeredPosition(relocatedPos);
                        lastEliteRepositionCount++;
                    }
                }
                else if (enemy.EnemyType != EnemyType.LordOfShadows && distSqr > despawnDistSqr)
                {
                    if (poolService.TryGetHandle(enemy.gameObject, out PoolHandle handle))
                    {
                        poolService.Release(handle);
                        lastStrayDespawnCount++;
                        releasedAny = true;
                    }
                }
            }

            if (releasedAny)
            {
                activeCount = poolService.GetActiveEnemiesNonAlloc(activeEnemyBuffer);
            }

            // Pass 2: Build 2x2 SpatialHashGrid2D (0 B GC)
            spatialGrid.Clear();
            for (int i = 0; i < activeCount; i++)
            {
                PooledEnemy enemy = activeEnemyBuffer[i];
                if (enemy == null || enemy.IsDead || enemy.IsPooled)
                {
                    continue;
                }

                Vector3 pos3 = enemy.transform.position;
                Vector2 pos2 = new Vector2(pos3.x, pos3.y);
                activePositionBuffer[i] = pos2;
                spatialGrid.Insert(i, pos2);
            }

            // Pass 3: Steer kinematically with <= 6-neighbor soft separation and facing flipX
            float clampW = Mathf.Max(1f, halfW - 0.25f);
            float clampH = Mathf.Max(1f, halfH - 0.25f);
            float bossClampW = Mathf.Max(1f, halfW - 1.25f);
            float bossClampH = Mathf.Max(1f, halfH - 1.25f);
            bool bossTelegraphing = waveDirector != null && waveDirector.IsBossTelegraphActive;
            int maxNeighborsSampled = 0;

            for (int i = 0; i < activeCount; i++)
            {
                PooledEnemy enemy = activeEnemyBuffer[i];
                if (enemy == null || enemy.IsPooled || enemy.IsDead)
                {
                    continue;
                }

                Vector2 currentPos = activePositionBuffer[i];
                Vector2 toPlayer = playerPos - currentPos;
                float distToPlayerSqr = toPlayer.sqrMagnitude;
                Vector2 chaseDir = distToPlayerSqr > 1e-6f
                    ? (toPlayer / Mathf.Sqrt(distToPlayerSqr))
                    : Vector2.zero;

                Vector2 separation = spatialGrid.ComputeSeparation(
                    i,
                    activePositionBuffer,
                    separationRadius,
                    DefaultMaxSeparationNeighbors);

                if (spatialGrid.LastQueriedNeighborCount > maxNeighborsSampled)
                {
                    maxNeighborsSampled = spatialGrid.LastQueriedNeighborCount;
                }

                bool isBoss = enemy.EnemyType == EnemyType.LordOfShadows;
                Vector2 velocity;
                Vector2 lookDir = toPlayer;

                if (isBoss && waveDirector != null &&
                    waveDirector.TryGetBossMotionOverride(out Vector2 bossOverrideVelocity, out Vector2 bossLookDir, out bool suppressStandardChase))
                {
                    velocity = suppressStandardChase
                        ? bossOverrideVelocity
                        : (chaseDir * enemy.MoveSpeed) + (separation * (separationStrength * 0.15f));
                    if (bossLookDir.sqrMagnitude > 1e-6f)
                    {
                        lookDir = bossLookDir;
                    }
                }
                else
                {
                    float speed = enemy.MoveSpeed;
                    float effectiveSep = isBoss ? separationStrength * 0.15f : separationStrength;
                    velocity = (chaseDir * speed) + (separation * effectiveSep);
                }

                Vector2 nextPos = currentPos + (velocity * dt);
                float limitW = isBoss ? bossClampW : clampW;
                float limitH = isBoss ? bossClampH : clampH;
                nextPos.x = Mathf.Clamp(nextPos.x, -limitW, limitW);
                nextPos.y = Mathf.Clamp(nextPos.y, -limitH, limitH);

                enemy.SetSteeredPosition(nextPos);
                if (Mathf.Abs(lookDir.x) > 0.001f)
                {
                    enemy.SetFlipX(lookDir.x < 0f);
                }

                bool bossVisualPulse = isBoss && (bossTelegraphing || (waveDirector != null && waveDirector.IsBossWindupVisualActive));
                enemy.TickMotionAnimation(dt, i * 0.6180339f, bossVisualPulse);
            }

            lastSteeredCount = activeCount;
            lastMaxNeighborsChecked = maxNeighborsSampled;
        }

        private void ResolveDependencies()
        {
            if (poolService == null)
            {
                poolService = Object.FindAnyObjectByType<ObjectPoolService>();
            }

            if (simulationCoordinator == null)
            {
                simulationCoordinator = Object.FindAnyObjectByType<SimulationCoordinator>();
            }

            if (runStateManager == null)
            {
                runStateManager = Object.FindAnyObjectByType<RunStateManager>();
            }

            if (runLifecycleController == null)
            {
                runLifecycleController = Object.FindAnyObjectByType<RunLifecycleController>();
            }

            if (arenaBounds == null)
            {
                arenaBounds = Object.FindAnyObjectByType<ArenaBounds>();
            }

            if (playerTransform == null)
            {
                PlayerMovement movement = Object.FindAnyObjectByType<PlayerMovement>();
                if (movement != null)
                {
                    playerTransform = movement.transform;
                }
            }

            if (waveDirector == null)
            {
                waveDirector = Object.FindAnyObjectByType<WaveDirector>();
            }
        }

        private Vector2 ResolvePlayerPosition()
        {
            if (playerTransform != null)
            {
                Vector3 pos = playerTransform.position;
                return new Vector2(pos.x, pos.y);
            }

            return Vector2.zero;
        }

        private void GetArenaHalfExtents(out float halfWidth, out float halfHeight)
        {
            if (arenaBounds != null)
            {
                halfWidth = arenaBounds.HalfWidth;
                halfHeight = arenaBounds.HalfHeight;
                return;
            }

            halfWidth = ArenaBounds.DefaultHalfWidth;
            halfHeight = ArenaBounds.DefaultHalfHeight;
        }

        private void SyncCoordinatorRegistration(bool shouldRegister)
        {
            if (registeredCoordinator != null &&
                (!shouldRegister || !ReferenceEquals(registeredCoordinator, simulationCoordinator)))
            {
                registeredCoordinator.UnregisterSteering(this);
                registeredCoordinator = null;
            }

            if (shouldRegister && simulationCoordinator != null && registeredCoordinator == null)
            {
                simulationCoordinator.RegisterSteering(this);
                registeredCoordinator = simulationCoordinator;
            }
        }

        private void SyncLifecycleRegistration(bool shouldRegister)
        {
            if (registeredLifecycleController != null &&
                (!shouldRegister || !ReferenceEquals(registeredLifecycleController, runLifecycleController)))
            {
                registeredLifecycleController.UnregisterResettable(this);
                registeredLifecycleController = null;
            }

            if (shouldRegister && runLifecycleController != null && registeredLifecycleController == null)
            {
                runLifecycleController.RegisterResettable(this);
                registeredLifecycleController = runLifecycleController;
            }
        }
    }
}
