using System;
using System.Collections.Generic;
using LastSpark.Core.Health;
using LastSpark.Core.Lifecycle;
using LastSpark.Core.Simulation;
using LastSpark.Core.State;
using LastSpark.Foundation.Config;
using LastSpark.Foundation.Events;
using LastSpark.Foundation.Movement;
using LastSpark.Foundation.Pooling;
using UnityEngine;
using Object = UnityEngine.Object;

namespace LastSpark.Feature.WaveAi
{
    /// <summary>
    /// Selectable monster wave pacing config profiles for Admin Tool testing.
    /// </summary>
    public enum MonsterPacingConfigProfile
    {
        /// <summary>Config 1: Current balanced pace multipliers (0.60x–0.66x, no post-Lv15 scaling).</summary>
        Config1Current = 0,

        /// <summary>Config 2: Original pre-nerf pace multipliers (0.82x–1.85x spawn, 0.78x–2.45x HP, 0.94x–1.32x speed, +Lv15 scaling).</summary>
        Config2Original = 1
    }

    /// <summary>
    /// Authoritative 8-minute (<c>480s</c>) wave director orchestrating enemy spawn curves
    /// (<c>wave_spawn_interval</c>, <c>scaled_enemy_hp</c>, corner-safe <c>valid_spawn_pos</c>),
    /// <c>0:02</c> 4-enemy opener, <c>1:30 / 3:00 / 5:00</c> priority Elites, <c>8:00</c>
    /// <see cref="RunFeatureFlags.IsBossModeEnabled"/> survival vs Boss switch, and non-retry cap handling
    /// (<c>Story 7-1</c>, <c>TR-wave-ai-001</c>, <c>TR-wave-ai-002</c>, <c>ADR-0002</c>, <c>ADR-0003</c>).
    /// Zero mutable static state for Unity 6.6 skipped Domain Reload resilience.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class WaveDirector : MonoBehaviour, IWaveTickable, IRunLifecycleResettable
    {
        private const int SpawnRingCandidateAttempts = 32;
        private const int DeterministicSectorSteps = 36;
        private const int MaxEnemyOrbs = 24;
        private const float TwoPi = Mathf.PI * 2f;

        private const string BossSpeakerName = "CHÚA TỂ BÓNG TỐI";
        private const string DialogueTier1 = "Ngọn đèn nhỏ bé kia... liệu ngươi cầm cự được bao lâu trong màn đêm của ta?";
        private const string DialogueTier2 = "Ngươi vẫn còn đứng vững sao? Để xem binh đoàn xương cốt và dơi đêm xé nát ngươi!";
        private const string DialogueTier3 = "Đừng hòng đứng yên một chỗ! Bóng tối sẽ nuốt chửng mọi kẻ chùn bước!";
        private const string DialogueTier4 = "Bình minh sẽ không bao giờ tới đâu! Toàn bộ quái vật địa ngục, tràn lên!";
        private const string DialogueBossSpawn = "Kẻ giữ lửa ngu ngốc... Ta là Chúa Tể Bóng Tối — đích thân ta sẽ dập tắt tàn lửa của ngươi!";
        private const string DialogueBossPhase2 = "Không thể nào! Ngọn lửa này dám thiêu đốt cả bóng tối?! Hãy nếm thử cơn thịnh nộ thật sự!";

        private enum BossPattern
        {
            Slam = 0,
            ShadowSpread = 1,
            ShadowDash = 2,
            AbyssalBarrage = 3
        }

        private struct EnemyOrbSlot
        {
            public bool Active;
            public Vector2 Position;
            public Vector2 Velocity;
            public float RemainingLife;
            public float HitRadius;
            public int Damage;
            public GameObject Go;
            public SpriteRenderer Renderer;
        }

        /// <summary>Interval between Boss AoE telegraph strikes in seconds (<c>6.0s</c>).</summary>
        public const float DefaultBossTelegraphCooldown = 6.0f;

        /// <summary>Boss AoE warning windup duration in seconds (<c>1.0s</c>).</summary>
        public const float DefaultBossTelegraphDuration = 1.0f;

        /// <summary>Boss AoE telegraph blast radius in world units (<c>3.2u</c>).</summary>
        public const float DefaultBossTelegraphRadius = 3.2f;

        /// <summary>Raw damage dealt by resolved Boss AoE telegraph (<c>40</c>, capped by anti-one-shot).</summary>
        public const int DefaultBossTelegraphDamage = 40;

        /// <summary>Phase 2 enraged Boss AoE blast radius in world units (<c>4.2u</c>).</summary>
        public const float Phase2BossTelegraphRadius = 4.2f;

        /// <summary>Phase 2 enraged Boss AoE warning duration in seconds (<c>0.85s</c>).</summary>
        public const float Phase2BossTelegraphDuration = 0.85f;

        /// <summary>Phase 2 enraged Boss AoE raw damage (<c>45</c>, anti-one-shot capped).</summary>
        public const int Phase2BossTelegraphDamage = 45;

        /// <summary>Boss Phase 2 transformation invulnerability pulse duration (<c>0.90s</c>).</summary>
        public const float BossPhase2TransitionDuration = 0.90f;

        /// <summary>Boss Phase 2 speed multiplier (<c>1.35x</c>).</summary>
        public const float BossPhase2SpeedMultiplier = 1.35f;

        [Header("Data-Driven Wave Configuration")]
        [SerializeField]
        private WaveDirectorConfigSO directorConfig;

        [SerializeField]
        private WaveVariantConfigSO[] waveVariants;

        [Header("Dependencies")]
        [SerializeField]
        private RunFeatureFlags featureFlags;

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
        private MonoBehaviour healthServiceBehaviour;

        private readonly List<WaveVariantConfigSO> activeVariants = new List<WaveVariantConfigSO>(4);
        private readonly List<WaveVariantConfigSO> ownedRuntimeVariants = new List<WaveVariantConfigSO>(4);
        private readonly List<EnemyConfigSO> ownedFallbackEnemyConfigs = new List<EnemyConfigSO>(5);
        private readonly PooledEnemy[] enemyScanBuffer = new PooledEnemy[PoolConfigSO.DefaultMaxActiveEnemies];
        private readonly EnemyOrbSlot[] enemyOrbPool = new EnemyOrbSlot[MaxEnemyOrbs];

        private WaveDirectorConfigSO ownedRuntimeDirectorConfig;
        private RunFeatureFlags ownedRuntimeFeatureFlags;
        private RunLifecycleController registeredLifecycleController;
        private SimulationCoordinator registeredCoordinator;
        private IHealthDamageService healthService;
        private Texture2D ownedOrbTexture;
        private Sprite ownedOrbSprite;
        private Transform enemyOrbContainer;
        private bool orbPoolInitialized;

        private EnemyConfigSO batRuntimeConfig;
        private EnemyConfigSO skeletonRuntimeConfig;
        private EnemyConfigSO pumpkinRuntimeConfig;
        private EnemyConfigSO eliteRuntimeConfig;
        private EnemyConfigSO bossRuntimeConfig;

        private bool isInitialized;
        private bool isSubscribed;

        private float elapsedSeconds;
        private int lastReportedWholeSecond = -1;
        private float spawnCooldownTimer;
        private bool openerSpawned;
        private bool elite1Spawned;
        private bool elite2Spawned;
        private bool elite3Spawned;
        private bool bossSpawned;
        private bool isBossActive;
        private bool victoryTriggered;
        private bool waveStopped;
        private PooledEnemy activeBoss;
        private uint activeBossGeneration;
        private float lastReportedBossHp = -1f;
        private bool bossTelegraphActive;
        private float bossTelegraphCooldown = DefaultBossTelegraphCooldown;
        private float bossTelegraphElapsed;
        private float bossTelegraphDurationActive = DefaultBossTelegraphDuration;
        private float bossTelegraphRadiusActive = DefaultBossTelegraphRadius;
        private int bossTelegraphDamageActive = DefaultBossTelegraphDamage;
        private Vector2 bossTelegraphCenter;

        private int currentPlayerLevel = 1;
        private int currentPaceTier = 1;
        private bool tier1DialogueSent;
        private MonsterPacingConfigProfile activeMonsterPacingProfile = MonsterPacingConfigProfile.Config1Current;
        private int adminPinnedLevelFloor;

        private int bossPhase = 1;
        private bool bossTransforming;
        private float bossTransformTimer;
        private bool bossDashWindup;
        private float bossDashWindupTimer;
        private bool bossDashActive;
        private float bossDashActiveTimer;
        private Vector2 bossDashDirection;
        private int bossPatternCursor;
        private BossPattern lastBossPattern = BossPattern.ShadowSpread;

        private bool hasPlayerMoveAnchor;
        private Vector2 playerMoveAnchor;
        private float stationarySeconds;
        private bool shadowHazardActive;
        private float shadowHazardElapsed;
        private float shadowHazardDuration = 1.15f;
        private float shadowHazardRadius = 2.2f;
        private int shadowHazardDamage = 24;
        private Vector2 shadowHazardCenter;
        private float periodicShadowHazardCooldown = 10.5f;
        private float enemyOrbCooldown = 4.2f;

        private int totalSpawnedCount;
        private int variantCursor;
        private WaveVariantConfigSO currentVariant;
        private bool rushScheduledThisRun;
        private bool rushCompletedThisRun;
        private float rushTriggerSeconds;
        private float rushRemainingSeconds;

        /// <summary>Elapsed active combat time in seconds (<c>[0, inf)</c>).</summary>
        public float ElapsedSeconds => elapsedSeconds;

        /// <summary>Current player level tracked from XP progression (<c>&gt;= 1</c>).</summary>
        public int CurrentPlayerLevel => currentPlayerLevel;

        /// <summary>Current difficulty Pace Tier (<c>1..4</c>).</summary>
        public int CurrentPaceTier => currentPaceTier;

        /// <summary>Active monster wave pacing config profile (<see cref="MonsterPacingConfigProfile.Config1Current"/> by default).</summary>
        public MonsterPacingConfigProfile ActiveMonsterPacingProfile => activeMonsterPacingProfile;

        /// <summary>Current Boss encounter phase (<c>1</c> or <c>2</c>).</summary>
        public int BossPhase => bossPhase;

        /// <summary>Whether Boss is currently playing its Phase 2 transformation pulse.</summary>
        public bool IsBossTransforming => bossTransforming;

        /// <summary>Whether Boss is currently charging or executing Shadow Dash.</summary>
        public bool IsBossDashActive => bossDashWindup || bossDashActive;

        /// <summary>Whether Boss should show a windup animation pulse (telegraph, dash windup, or transformation).</summary>
        public bool IsBossWindupVisualActive => bossTelegraphActive || bossDashWindup || bossTransforming;

        /// <summary>Whether an anti-camping Shadow Hazard telegraph is currently active.</summary>
        public bool IsShadowHazardActive => shadowHazardActive;

        /// <summary>Count of currently flying enemy/Boss Shadow Orbs.</summary>
        public int ActiveEnemyOrbCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < enemyOrbPool.Length; i++)
                {
                    if (enemyOrbPool[i].Active)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        /// <summary>Target survival duration in seconds (<c>480s</c> default).</summary>
        public float TargetDurationSeconds => ResolveDirectorConfig().RunTargetDurationSeconds;

        /// <summary>Remaining seconds until next regular wave spawn.</summary>
        public float SpawnCooldownTimer => spawnCooldownTimer;

        /// <summary>Whether the 0:02 4-enemy opener has been released this run.</summary>
        public bool OpenerSpawned => openerSpawned;

        /// <summary>Number of priority Elites spawned so far this run (<c>0..3</c>).</summary>
        public int ElitesSpawnedCount => (elite1Spawned ? 1 : 0) + (elite2Spawned ? 1 : 0) + (elite3Spawned ? 1 : 0);

        /// <summary>Whether Boss Lord of Shadows is currently active (<c>2.5x</c> dampener enabled).</summary>
        public bool IsBossActive => isBossActive;

        /// <summary>Whether Boss encounter has spawned this run.</summary>
        public bool BossSpawned => bossSpawned;

        /// <summary>Whether Victory has been triggered this run.</summary>
        public bool VictoryTriggered => victoryTriggered;

        /// <summary>Active Boss instance if spawned and alive, else null.</summary>
        public PooledEnemy ActiveBoss => activeBoss;

        /// <summary>Whether Boss <c>1.0s [!]</c> AoE telegraph is currently winding up.</summary>
        public bool IsBossTelegraphActive => bossTelegraphActive;

        /// <summary>Normalized Boss telegraph progress (<c>[0, 1]</c>).</summary>
        public float BossTelegraphProgress01 => bossTelegraphActive
            ? Mathf.Clamp01(bossTelegraphElapsed / Mathf.Max(0.1f, bossTelegraphDurationActive))
            : 0f;

        /// <summary>World-space center of active Boss AoE telegraph.</summary>
        public Vector2 BossTelegraphCenter => bossTelegraphCenter;

        /// <summary>World-space radius of active Boss AoE telegraph.</summary>
        public float BossTelegraphRadius => bossTelegraphRadiusActive;

        /// <summary>Active wave variant preset for this run.</summary>
        public WaveVariantConfigSO CurrentVariant => currentVariant;

        /// <summary>Total enemies acquired via WaveDirector during this run.</summary>
        public int TotalSpawnedCount => totalSpawnedCount;

        private void Awake()
        {
            EnsureInitialized();
        }

        private void OnEnable()
        {
            EnsureInitialized();
            SyncCoordinatorRegistration(true);
            SyncLifecycleRegistration(true);
            SubscribeBusEvents();
        }

        private void OnDisable()
        {
            UnsubscribeBusEvents();
            SyncCoordinatorRegistration(false);
            SyncLifecycleRegistration(false);
        }

        private void OnDestroy()
        {
            UnsubscribeBusEvents();
            SyncCoordinatorRegistration(false);
            SyncLifecycleRegistration(false);
            DestroyOwnedRuntimeAssets();
        }

        /// <summary>
        /// Explicitly injects dependencies for deterministic EditMode/PlayMode test setups.
        /// </summary>
        public void Configure(
            WaveDirectorConfigSO customDirectorConfig = null,
            RunFeatureFlags customFeatureFlags = null,
            ObjectPoolService targetPoolService = null,
            SimulationCoordinator targetCoordinator = null,
            RunStateManager targetRunStateManager = null,
            RunLifecycleController targetLifecycleController = null,
            ArenaBounds targetArenaBounds = null,
            Transform targetPlayerTransform = null,
            WaveVariantConfigSO[] customVariants = null,
            IHealthDamageService targetHealthService = null)
        {
            if (customDirectorConfig != null)
            {
                directorConfig = customDirectorConfig;
            }

            if (customFeatureFlags != null)
            {
                featureFlags = customFeatureFlags;
            }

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

            if (targetHealthService != null)
            {
                healthService = targetHealthService;
            }

            if (customVariants != null)
            {
                waveVariants = customVariants;
                RebuildVariants();
            }
            else if (activeVariants.Count == 0)
            {
                RebuildVariants();
            }

            isInitialized = true;
            EnsureOrbPoolInitialized();
            ResetRun();
            SyncCoordinatorRegistration(isActiveAndEnabled);
            SyncLifecycleRegistration(isActiveAndEnabled);
            if (isActiveAndEnabled)
            {
                SubscribeBusEvents();
            }
        }

        /// <summary>
        /// Evaluates the current difficulty Pace Tier (<c>1..4</c>) from run clock and player level.
        /// </summary>
        public static int ComputePaceTier(float currentElapsedSeconds, int playerLevel)
        {
            float safeSec = (!float.IsNaN(currentElapsedSeconds) && !float.IsInfinity(currentElapsedSeconds) && currentElapsedSeconds > 0f)
                ? currentElapsedSeconds
                : 0f;
            int safeLv = Mathf.Max(1, playerLevel);

            if (safeSec >= 360f || safeLv >= 15)
            {
                return 4;
            }

            if (safeSec >= 210f || safeLv >= 10)
            {
                return 3;
            }

            if (safeSec >= 90f || safeLv >= 5)
            {
                return 2;
            }

            return 1;
        }

        /// <summary>
        /// Computes runtime Pace Tier multipliers for spawn rate, enemy HP, movement speed, and knockback resistance
        /// using the default Config 1 profile.
        /// </summary>
        public static void GetPaceMultipliers(
            int paceTier,
            int playerLevel,
            out float spawnRateMultiplier,
            out float hpMultiplier,
            out float speedMultiplier,
            out float knockbackScale)
        {
            GetPaceMultipliers(
                paceTier,
                playerLevel,
                MonsterPacingConfigProfile.Config1Current,
                out spawnRateMultiplier,
                out hpMultiplier,
                out speedMultiplier,
                out knockbackScale);
        }

        /// <summary>
        /// Computes runtime Pace Tier multipliers for spawn rate, enemy HP, movement speed, and knockback resistance
        /// for the specified <see cref="MonsterPacingConfigProfile"/>.
        /// </summary>
        public static void GetPaceMultipliers(
            int paceTier,
            int playerLevel,
            MonsterPacingConfigProfile profile,
            out float spawnRateMultiplier,
            out float hpMultiplier,
            out float speedMultiplier,
            out float knockbackScale)
        {
            int clampedTier = Mathf.Clamp(paceTier, 1, 4);
            int safeLv = Mathf.Max(1, playerLevel);

            if (profile == MonsterPacingConfigProfile.Config2Original)
            {
                switch (clampedTier)
                {
                    case 2:
                        spawnRateMultiplier = 1.20f;
                        hpMultiplier = 1.15f;
                        speedMultiplier = 1.08f;
                        knockbackScale = 0.85f;
                        break;
                    case 3:
                        spawnRateMultiplier = 1.50f;
                        hpMultiplier = 1.65f;
                        speedMultiplier = 1.20f;
                        knockbackScale = 0.60f;
                        break;
                    case 4:
                        spawnRateMultiplier = 1.85f;
                        hpMultiplier = 2.45f;
                        speedMultiplier = 1.32f;
                        knockbackScale = 0.40f;
                        break;
                    default:
                        spawnRateMultiplier = 0.82f;
                        hpMultiplier = 0.78f;
                        speedMultiplier = 0.94f;
                        knockbackScale = 1.0f;
                        break;
                }

                int excessLevels = Mathf.Max(0, safeLv - 15);
                if (excessLevels > 0)
                {
                    hpMultiplier += Mathf.Min(1.20f, excessLevels * 0.05f);
                    speedMultiplier += Mathf.Min(0.18f, excessLevels * 0.012f);
                }

                return;
            }

            switch (clampedTier)
            {
                case 2:
                    spawnRateMultiplier = 0.62f;
                    hpMultiplier = 0.62f;
                    speedMultiplier = 0.62f;
                    knockbackScale = 0.85f;
                    break;
                case 3:
                    spawnRateMultiplier = 0.64f;
                    hpMultiplier = 0.64f;
                    speedMultiplier = 0.64f;
                    knockbackScale = 0.60f;
                    break;
                case 4:
                    spawnRateMultiplier = 0.66f;
                    hpMultiplier = 0.66f;
                    speedMultiplier = 0.66f;
                    knockbackScale = 0.40f;
                    break;
                default:
                    spawnRateMultiplier = 0.60f;
                    hpMultiplier = 0.60f;
                    speedMultiplier = 0.60f;
                    knockbackScale = 1.0f;
                    break;
            }
        }

        /// <summary>
        /// Switches the active monster pacing config profile (Config 1 Current vs Config 2 Original)
        /// and immediately updates speed &amp; knockback scaling on active regular enemies.
        /// </summary>
        public void SetMonsterPacingProfile(MonsterPacingConfigProfile profile)
        {
            EnsureInitialized();
            activeMonsterPacingProfile = profile;
            ApplyPaceMultipliersToActiveRegularEnemies();
        }

        /// <summary>
        /// Jumps the run clock and difficulty pace tier directly to a target milestone timestamp
        /// (e.g., <c>0:00</c>, <c>1:30</c>, <c>3:30</c>, <c>6:00</c>, or <c>8:00</c>) for Admin Tool testing.
        /// </summary>
        public void JumpToPaceMilestoneAdmin(float targetSeconds)
        {
            EnsureInitialized();
            WaveDirectorConfigSO cfg = ResolveDirectorConfig();
            float clampedSec = Mathf.Max(0f, targetSeconds);

            elapsedSeconds = clampedSec;
            lastReportedWholeSecond = Mathf.FloorToInt(elapsedSeconds);
            victoryTriggered = false;
            waveStopped = false;

            openerSpawned = clampedSec >= cfg.OpenerTimeSeconds;
            elite1Spawned = clampedSec > cfg.Elite1TimeSeconds;
            elite2Spawned = clampedSec > cfg.Elite2TimeSeconds;
            elite3Spawned = clampedSec > cfg.Elite3TimeSeconds;

            int targetTier = ComputePaceTier(clampedSec, 1);
            currentPaceTier = targetTier;
            adminPinnedLevelFloor = currentPlayerLevel;
            tier1DialogueSent = true;

            float interval = ComputeWaveSpawnInterval(
                elapsedSeconds / 60f,
                isBossActive,
                cfg.BaseSpawnInterval,
                cfg.SpawnAccelRate,
                cfg.MinSpawnInterval,
                cfg.BossSpawnDampener);
            spawnCooldownTimer = Mathf.Min(spawnCooldownTimer, interval);

            ApplyPaceMultipliersToActiveRegularEnemies();

            GameEventBus.RaiseWaveClockUpdated(
                new WaveClockUpdatedEvent(elapsedSeconds, cfg.RunTargetDurationSeconds));

            GetPaceTierPresentation(currentPaceTier, out string tierTitle, out string dialogue);
            GameEventBus.RaisePaceTierChanged(
                new PaceTierChangedEvent(currentPaceTier, tierTitle, elapsedSeconds, currentPlayerLevel));
            GameEventBus.RaiseBossDialogue(
                new BossDialogueEvent(BossSpeakerName, dialogue, 4.5f, isPhase2Enraged: false));

            if (clampedSec >= cfg.RunTargetDurationSeconds && !bossSpawned && ResolveFeatureFlags().IsBossModeEnabled)
            {
                if (TrySpawnPriorityEnemy(ResolveBossConfig(), WaveDirectorConfigSO.DefaultBossBaseHp, isBoss: true))
                {
                    bossSpawned = true;
                    isBossActive = true;
                }
            }
        }

        /// <summary>
        /// Forces the final Boss encounter into Phase <c>1</c> or Phase <c>2</c> for Admin Tool testing.
        /// Automatically spawns the Boss if not currently active on the arena.
        /// </summary>
        /// <param name="targetPhase">Target Boss phase (<c>1</c> or <c>2</c>).</param>
        /// <returns><c>true</c> if the Boss phase was applied; <c>false</c> if Boss could not be spawned.</returns>
        public bool SetBossPhaseAdmin(int targetPhase)
        {
            EnsureInitialized();
            int clampedPhase = targetPhase >= 2 ? 2 : 1;

            bool hasLiveBoss = activeBoss != null &&
                               !activeBoss.IsDead &&
                               !activeBoss.IsPooled &&
                               activeBoss.GenerationId == activeBossGeneration;

            if (!hasLiveBoss)
            {
                WaveDirectorConfigSO cfg = ResolveDirectorConfig();
                if (!TrySpawnPriorityEnemy(ResolveBossConfig(), WaveDirectorConfigSO.DefaultBossBaseHp, isBoss: true))
                {
                    return false;
                }

                bossSpawned = true;
                isBossActive = true;
                victoryTriggered = false;
                waveStopped = false;
                if (elapsedSeconds < cfg.RunTargetDurationSeconds)
                {
                    elapsedSeconds = cfg.RunTargetDurationSeconds;
                    lastReportedWholeSecond = Mathf.FloorToInt(elapsedSeconds);
                    GameEventBus.RaiseWaveClockUpdated(
                        new WaveClockUpdatedEvent(elapsedSeconds, cfg.RunTargetDurationSeconds));
                }
            }

            if (clampedPhase == 2)
            {
                float halfHp = Mathf.Max(1f, activeBoss.MaxHp * 0.5f);
                if (activeBoss.CurrentHp > halfHp)
                {
                    activeBoss.SetHp(halfHp);
                    lastReportedBossHp = activeBoss.CurrentHp;
                    GameEventBus.RaiseBossHpChanged(new BossHpChangedEvent(activeBoss.CurrentHp, activeBoss.MaxHp));
                }

                EnterBossPhase2();
                return true;
            }

            // Transition / reset cleanly to Phase 1
            bossPhase = 1;
            bossTransforming = false;
            bossTransformTimer = 0f;
            bossDashWindup = false;
            bossDashActive = false;
            bossDashWindupTimer = 0f;
            bossDashActiveTimer = 0f;
            bossPatternCursor = 0;
            lastBossPattern = BossPattern.ShadowSpread;

            if (bossTelegraphActive)
            {
                bossTelegraphActive = false;
                bossTelegraphElapsed = 0f;
                GameEventBus.RaiseBossTelegraphChanged(
                    new BossTelegraphStateEvent(false, 0f, bossTelegraphCenter, bossTelegraphRadiusActive));
            }

            bossTelegraphDurationActive = DefaultBossTelegraphDuration;
            bossTelegraphRadiusActive = DefaultBossTelegraphRadius;
            bossTelegraphDamageActive = DefaultBossTelegraphDamage;
            bossTelegraphCooldown = 2.0f;

            // Keep Boss HP above 50% (full HP) so TickActiveBossEncounter does not immediately re-trigger Phase 2.
            if (activeBoss.CurrentHp <= activeBoss.MaxHp * 0.5f)
            {
                activeBoss.SetHp(activeBoss.MaxHp);
            }

            activeBoss.SetInvulnerable(false);
            activeBoss.SetBossTransforming(false);
            activeBoss.SetBossPhase2Visual(false);
            activeBoss.SetRuntimeSpeedMultiplier(1.0f);

            lastReportedBossHp = activeBoss.CurrentHp;
            GameEventBus.RaiseBossPhaseChanged(new BossPhaseChangedEvent(1, activeBoss.CurrentHp, activeBoss.MaxHp));
            GameEventBus.RaiseBossHpChanged(new BossHpChangedEvent(activeBoss.CurrentHp, activeBoss.MaxHp));
            GameEventBus.RaiseBossDialogue(
                new BossDialogueEvent(BossSpeakerName, DialogueBossSpawn, 4.5f, isPhase2Enraged: false));
            return true;
        }

        private void ApplyPaceMultipliersToActiveRegularEnemies()
        {
            if (poolService == null || !poolService.IsInitialized)
            {
                return;
            }

            GetPaceMultipliers(
                currentPaceTier,
                currentPlayerLevel,
                activeMonsterPacingProfile,
                out _,
                out _,
                out float paceSpeedMult,
                out float paceKnockbackScale);

            int activeCount = poolService.GetActiveEnemiesNonAlloc(enemyScanBuffer);
            for (int i = 0; i < activeCount; i++)
            {
                PooledEnemy enemy = enemyScanBuffer[i];
                if (enemy == null || enemy.IsDead || enemy.IsPooled || enemy.IsPriority)
                {
                    continue;
                }

                enemy.SetRuntimeSpeedMultiplier(paceSpeedMult);
                enemy.SetKnockbackScaleOverride(paceKnockbackScale);
            }
        }

        private static void GetPaceTierPresentation(int tier, out string title, out string dialogue)
        {
            switch (Mathf.Clamp(tier, 1, 4))
            {
                case 2:
                    title = "Mốc 2: Trỗi Dậy";
                    dialogue = DialogueTier2;
                    break;
                case 3:
                    title = "Mốc 3: Bao Vây";
                    dialogue = DialogueTier3;
                    break;
                case 4:
                    title = "Mốc 4: Cuồng Nộ";
                    dialogue = DialogueTier4;
                    break;
                default:
                    title = "Mốc 1: Khởi Đầu";
                    dialogue = DialogueTier1;
                    break;
            }
        }

        /// <summary>
        /// Supplies kinematic Boss velocity overrides during Phase 2 transitions or Shadow Dash.
        /// </summary>
        public bool TryGetBossMotionOverride(
            out Vector2 overrideVelocity,
            out Vector2 faceDirection,
            out bool suppressStandardChase)
        {
            overrideVelocity = Vector2.zero;
            faceDirection = Vector2.zero;
            suppressStandardChase = false;

            if (activeBoss == null || activeBoss.IsDead || activeBoss.IsPooled)
            {
                return false;
            }

            if (bossTransforming)
            {
                suppressStandardChase = true;
                return true;
            }

            if (bossDashWindup)
            {
                faceDirection = bossDashDirection;
                suppressStandardChase = true;
                return true;
            }

            if (bossDashActive)
            {
                overrideVelocity = bossDashDirection * 17.0f;
                faceDirection = bossDashDirection;
                suppressStandardChase = true;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Evaluates GDD <c>wave_spawn_interval</c>:
        /// <c>max(min_spawn_interval, base_spawn_interval * exp(-spawn_accel_rate * elapsed_minutes)) * (is_boss_active ? boss_spawn_dampener : 1.0)</c>.
        /// </summary>
        public static float ComputeWaveSpawnInterval(
            float elapsedMinutes,
            bool bossActive,
            float baseSpawnInterval = WaveDirectorConfigSO.DefaultBaseSpawnInterval,
            float spawnAccelRate = WaveDirectorConfigSO.DefaultSpawnAccelRate,
            float minSpawnInterval = WaveDirectorConfigSO.DefaultMinSpawnInterval,
            float bossSpawnDampener = WaveDirectorConfigSO.DefaultBossSpawnDampener)
        {
            float safeMinutes = (!float.IsNaN(elapsedMinutes) && !float.IsInfinity(elapsedMinutes) && elapsedMinutes > 0f)
                ? elapsedMinutes
                : 0f;
            float safeBase = (!float.IsNaN(baseSpawnInterval) && !float.IsInfinity(baseSpawnInterval) && baseSpawnInterval > 0.05f)
                ? baseSpawnInterval
                : WaveDirectorConfigSO.DefaultBaseSpawnInterval;
            float safeAccel = (!float.IsNaN(spawnAccelRate) && !float.IsInfinity(spawnAccelRate) && spawnAccelRate >= 0f)
                ? spawnAccelRate
                : WaveDirectorConfigSO.DefaultSpawnAccelRate;
            float safeMin = (!float.IsNaN(minSpawnInterval) && !float.IsInfinity(minSpawnInterval) && minSpawnInterval > 0.01f)
                ? minSpawnInterval
                : WaveDirectorConfigSO.DefaultMinSpawnInterval;
            float safeDampener = (!float.IsNaN(bossSpawnDampener) && !float.IsInfinity(bossSpawnDampener) && bossSpawnDampener >= 1f)
                ? bossSpawnDampener
                : WaveDirectorConfigSO.DefaultBossSpawnDampener;

            float raw = safeBase * Mathf.Exp(-safeAccel * safeMinutes);
            float baseClamped = Mathf.Max(safeMin, raw);
            return bossActive ? baseClamped * safeDampener : baseClamped;
        }

        /// <summary>
        /// Returns the active wave spawn batch size (<c>1</c> before <c>2:00</c>, <c>2</c> in <c>2:00..5:00</c>, <c>3</c> at <c>&gt;= 5:00</c>).
        /// </summary>
        public static int ComputeSpawnBatchSize(float currentElapsedSeconds)
        {
            if (float.IsNaN(currentElapsedSeconds) || currentElapsedSeconds < 120f)
            {
                return 1;
            }

            return currentElapsedSeconds < 300f ? 2 : 3;
        }

        /// <summary>
        /// Evaluates GDD <c>scaled_enemy_hp</c>:
        /// <c>max(1, round(enemy_base_hp * (1 + hp_growth_per_minute * elapsed_minutes)))</c>.
        /// </summary>
        public static int ComputeScaledEnemyHp(
            float enemyBaseHp,
            float elapsedMinutes,
            float hpGrowthPerMinute = WaveDirectorConfigSO.DefaultHpGrowthPerMinute)
        {
            float safeBase = (!float.IsNaN(enemyBaseHp) && !float.IsInfinity(enemyBaseHp) && enemyBaseHp >= 1f)
                ? enemyBaseHp
                : 1f;
            float safeMinutes = (!float.IsNaN(elapsedMinutes) && !float.IsInfinity(elapsedMinutes) && elapsedMinutes > 0f)
                ? elapsedMinutes
                : 0f;
            float safeGrowth = (!float.IsNaN(hpGrowthPerMinute) && !float.IsInfinity(hpGrowthPerMinute) && hpGrowthPerMinute >= 0f)
                ? hpGrowthPerMinute
                : WaveDirectorConfigSO.DefaultHpGrowthPerMinute;

            return Mathf.Max(1, Mathf.RoundToInt(safeBase * (1f + safeGrowth * safeMinutes)));
        }

        /// <summary>
        /// Samples a corner-safe spawn position inside <c>[-arenaHalfW + margin, +arenaHalfW - margin] x [-arenaHalfH + margin, +arenaHalfH - margin]</c>
        /// at <c>&gt;= minSafeDistance</c> from <paramref name="playerPos"/> without emitting GC allocations.
        /// </summary>
        public static bool TrySampleValidSpawnPosition(
            Vector2 playerPos,
            float arenaHalfWidth,
            float arenaHalfHeight,
            float arenaMargin,
            float ringMinRadius,
            float ringMaxRadius,
            float minSafeDistance,
            out Vector2 spawnPos,
            Func<float> customSample01 = null)
        {
            float safeHalfW = Mathf.Max(1f, arenaHalfWidth - Mathf.Max(0f, arenaMargin));
            float safeHalfH = Mathf.Max(1f, arenaHalfHeight - Mathf.Max(0f, arenaMargin));
            float minSafeDistSqr = minSafeDistance * minSafeDistance;
            float safeRingMin = Mathf.Max(0.5f, ringMinRadius);
            float safeRingMax = Mathf.Max(safeRingMin, ringMaxRadius);

            // 1. Monte-Carlo ring candidates (fast path, zero heap alloc)
            for (int attempt = 0; attempt < SpawnRingCandidateAttempts; attempt++)
            {
                float angleSample = customSample01 != null ? customSample01() : UnityEngine.Random.value;
                float radiusSample = customSample01 != null ? customSample01() : UnityEngine.Random.value;
                float angle = angleSample * TwoPi;
                float radius = Mathf.Lerp(safeRingMin, safeRingMax, Mathf.Clamp01(radiusSample));

                Vector2 candidate = new Vector2(
                    playerPos.x + Mathf.Cos(angle) * radius,
                    playerPos.y + Mathf.Sin(angle) * radius);

                if (IsValidSpawnCandidate(candidate, playerPos, safeHalfW, safeHalfH, minSafeDistSqr))
                {
                    spawnPos = candidate;
                    return true;
                }
            }

            // 2. Deterministic inward sector scan across 36 evenly spaced angles
            float phaseSample = customSample01 != null ? customSample01() : UnityEngine.Random.value;
            float baseAngle = phaseSample * TwoPi;
            float stepAngle = TwoPi / DeterministicSectorSteps;

            for (int rPass = 0; rPass < 3; rPass++)
            {
                float radius = rPass == 0
                    ? Mathf.Lerp(safeRingMin, safeRingMax, 0.5f)
                    : (rPass == 1 ? safeRingMin : Mathf.Max(minSafeDistance, safeRingMin * 0.75f));

                for (int s = 0; s < DeterministicSectorSteps; s++)
                {
                    float angle = baseAngle + s * stepAngle;
                    Vector2 candidate = new Vector2(
                        playerPos.x + Mathf.Cos(angle) * radius,
                        playerPos.y + Mathf.Sin(angle) * radius);

                    if (IsValidSpawnCandidate(candidate, playerPos, safeHalfW, safeHalfH, minSafeDistSqr))
                    {
                        spawnPos = candidate;
                        return true;
                    }
                }
            }

            // 3. Fallback corner of safe bounds maximizing distance from player
            Vector2 cornerA = new Vector2(playerPos.x >= 0f ? -safeHalfW : safeHalfW, playerPos.y >= 0f ? -safeHalfH : safeHalfH);
            spawnPos = cornerA;
            return (cornerA - playerPos).sqrMagnitude >= minSafeDistSqr;
        }

        /// <inheritdoc />
        public void TickWave(float dt)
        {
            if (Time.timeScale <= 0f || (runStateManager != null && !runStateManager.IsPlaying) || waveStopped)
            {
                return;
            }

            if (dt <= 0f || float.IsNaN(dt) || float.IsInfinity(dt))
            {
                return;
            }

            EnsureInitialized();
            WaveDirectorConfigSO cfg = ResolveDirectorConfig();

            elapsedSeconds += dt;
            if (!tier1DialogueSent)
            {
                tier1DialogueSent = true;
                GameEventBus.RaisePaceTierChanged(
                    new PaceTierChangedEvent(1, "Mốc 1: Khởi Đầu", elapsedSeconds, currentPlayerLevel));
                GameEventBus.RaiseBossDialogue(
                    new BossDialogueEvent(BossSpeakerName, DialogueTier1, 4.5f, isPhase2Enraged: false));
            }

            EvaluatePaceTierEscalation();

            int currentWholeSec = Mathf.FloorToInt(elapsedSeconds);
            if (currentWholeSec != lastReportedWholeSecond)
            {
                lastReportedWholeSecond = currentWholeSec;
                GameEventBus.RaiseWaveClockUpdated(
                    new WaveClockUpdatedEvent(elapsedSeconds, cfg.RunTargetDurationSeconds));
            }

            // 0:02 4-enemy opener (skipped when elapsed time jumps straight to >= 60s in tests)
            if (!openerSpawned && elapsedSeconds >= cfg.OpenerTimeSeconds)
            {
                openerSpawned = true;
                if (elapsedSeconds < 60f)
                {
                    SpawnOpenerWave();
                }
            }

            // Scheduled priority Elites at 1:30 / 3:00 / 5:00
            if (!elite1Spawned && elapsedSeconds >= cfg.Elite1TimeSeconds)
            {
                elite1Spawned = true;
                TrySpawnPriorityEnemy(ResolveEliteConfig(), cfg.EliteBaseHpForFallback(), isBoss: false);
            }

            if (!elite2Spawned && elapsedSeconds >= cfg.Elite2TimeSeconds)
            {
                elite2Spawned = true;
                TrySpawnPriorityEnemy(ResolveEliteConfig(), cfg.EliteBaseHpForFallback(), isBoss: false);
            }

            if (!elite3Spawned && elapsedSeconds >= cfg.Elite3TimeSeconds)
            {
                elite3Spawned = true;
                TrySpawnPriorityEnemy(ResolveEliteConfig(), cfg.EliteBaseHpForFallback(), isBoss: false);
            }

            // 08:00 (480s) Victory vs Boss encounter toggle
            if (!bossSpawned && !victoryTriggered && elapsedSeconds >= cfg.RunTargetDurationSeconds)
            {
                if (ResolveFeatureFlags().IsBossModeEnabled)
                {
                    if (TrySpawnPriorityEnemy(ResolveBossConfig(), WaveDirectorConfigSO.DefaultBossBaseHp, isBoss: true))
                    {
                        bossSpawned = true;
                        isBossActive = true;
                    }
                }
                else
                {
                    TriggerVictoryOutcome();
                    return;
                }
            }

            // Random Swarm Rush burst (10s window once in Phase 2-3)
            if (rushScheduledThisRun && !rushCompletedThisRun)
            {
                if (rushRemainingSeconds > 0f)
                {
                    rushRemainingSeconds -= dt;
                    if (rushRemainingSeconds <= 0f)
                    {
                        rushRemainingSeconds = 0f;
                        rushCompletedThisRun = true;
                    }
                }
                else if (elapsedSeconds >= rushTriggerSeconds)
                {
                    rushRemainingSeconds = currentVariant != null ? currentVariant.SwarmRushDurationSeconds : 10f;
                }
            }

            // Continuous wave pacing tick scaled by active Pace Tier
            GetPaceMultipliers(
                currentPaceTier,
                currentPlayerLevel,
                activeMonsterPacingProfile,
                out float paceRateMult,
                out _,
                out _,
                out _);
            float rushMult = rushRemainingSeconds > 0f && currentVariant != null
                ? currentVariant.SwarmRushRateMultiplier
                : 1f;
            spawnCooldownTimer -= dt * rushMult * paceRateMult;
            if (spawnCooldownTimer <= 0f)
            {
                SpawnRegularWaveBatch();
                float interval = ComputeWaveSpawnInterval(
                    elapsedSeconds / 60f,
                    isBossActive,
                    cfg.BaseSpawnInterval,
                    cfg.SpawnAccelRate,
                    cfg.MinSpawnInterval,
                    cfg.BossSpawnDampener);
                spawnCooldownTimer = interval;
            }

            TickAntiCampingAndOrbs(dt);
            TickEnemyOrbs(dt);
            TickActiveBossEncounter(dt);
        }

        /// <summary>
        /// Immediately starts the Boss <c>1.0s [!]</c> telegraph AoE if an active Boss is present
        /// (intended for deterministic PlayMode verification).
        /// </summary>
        /// <returns><c>true</c> if telegraph started; <c>false</c> when no active Boss is alive.</returns>
        public bool TriggerBossTelegraphNow()
        {
            if (activeBoss == null ||
                activeBoss.IsDead ||
                activeBoss.IsPooled ||
                activeBoss.GenerationId != activeBossGeneration)
            {
                return false;
            }

            StartBossTelegraph(
                bossPhase >= 2 ? Phase2BossTelegraphRadius : DefaultBossTelegraphRadius,
                bossPhase >= 2 ? Phase2BossTelegraphDuration : DefaultBossTelegraphDuration,
                bossPhase >= 2 ? Phase2BossTelegraphDamage : DefaultBossTelegraphDamage,
                predictPlayerOffset: false);
            return true;
        }

        private void TickActiveBossEncounter(float dt)
        {
            if (activeBoss == null ||
                activeBoss.IsDead ||
                activeBoss.IsPooled ||
                activeBoss.GenerationId != activeBossGeneration)
            {
                if (bossTelegraphActive)
                {
                    bossTelegraphActive = false;
                    bossTelegraphElapsed = 0f;
                    GameEventBus.RaiseBossTelegraphChanged(
                        new BossTelegraphStateEvent(false, 0f, bossTelegraphCenter, bossTelegraphRadiusActive));
                }

                bossDashWindup = false;
                bossDashActive = false;
                bossTransforming = false;
                return;
            }

            if (!Mathf.Approximately(activeBoss.CurrentHp, lastReportedBossHp))
            {
                lastReportedBossHp = activeBoss.CurrentHp;
                GameEventBus.RaiseBossHpChanged(new BossHpChangedEvent(activeBoss.CurrentHp, activeBoss.MaxHp));
            }

            // Trigger Boss Phase 2 transition once at <= 50% HP while still alive
            if (bossPhase == 1 && !bossTransforming && activeBoss.CurrentHp > 0f && activeBoss.CurrentHp <= activeBoss.MaxHp * 0.5f)
            {
                EnterBossPhase2();
                return;
            }

            if (bossTransforming)
            {
                bossTransformTimer -= dt;
                if (bossTransformTimer <= 0f)
                {
                    bossTransforming = false;
                    bossTransformTimer = 0f;
                    activeBoss.SetInvulnerable(false);
                    activeBoss.SetBossTransforming(false);
                    bossTelegraphCooldown = 0.75f;
                }

                return;
            }

            if (bossDashWindup)
            {
                bossDashWindupTimer -= dt;
                if (bossDashWindupTimer <= 0f)
                {
                    bossDashWindup = false;
                    bossDashActive = true;
                    bossDashActiveTimer = 0.45f;
                }

                return;
            }

            if (bossDashActive)
            {
                bossDashActiveTimer -= dt;
                if (bossDashActiveTimer <= 0f)
                {
                    bossDashActive = false;
                    bossTelegraphCooldown = 2.8f;
                }

                return;
            }

            if (!bossTelegraphActive)
            {
                bossTelegraphCooldown -= dt;
                if (bossTelegraphCooldown <= 0f)
                {
                    ExecuteNextBossPattern();
                }

                return;
            }

            bossTelegraphElapsed += dt;
            if (bossTelegraphElapsed < bossTelegraphDurationActive)
            {
                GameEventBus.RaiseBossTelegraphChanged(
                    new BossTelegraphStateEvent(
                        true,
                        Mathf.Clamp01(bossTelegraphElapsed / Mathf.Max(0.1f, bossTelegraphDurationActive)),
                        bossTelegraphCenter,
                        bossTelegraphRadiusActive));
                return;
            }

            Vector2 playerPos = ResolvePlayerPosition();
            if ((playerPos - bossTelegraphCenter).sqrMagnitude <= bossTelegraphRadiusActive * bossTelegraphRadiusActive)
            {
                ResolveHealthService()?.ApplyPlayerHit(bossTelegraphDamageActive, isTelegraphedBossHit: true);
            }

            bossTelegraphActive = false;
            bossTelegraphElapsed = 0f;
            bossTelegraphCooldown = bossPhase >= 2 ? 3.1f : 5.2f;
            GameEventBus.RaiseBossTelegraphChanged(
                new BossTelegraphStateEvent(false, 1f, bossTelegraphCenter, bossTelegraphRadiusActive));
        }

        private void EnterBossPhase2()
        {
            bossPhase = 2;
            bossTransforming = true;
            bossTransformTimer = BossPhase2TransitionDuration;
            bossDashWindup = false;
            bossDashActive = false;
            bossPatternCursor = 0;

            if (bossTelegraphActive)
            {
                bossTelegraphActive = false;
                bossTelegraphElapsed = 0f;
                GameEventBus.RaiseBossTelegraphChanged(
                    new BossTelegraphStateEvent(false, 0f, bossTelegraphCenter, bossTelegraphRadiusActive));
            }

            EnemyConfigSO eliteCfg = ResolveEliteConfig();
            activeBoss.SetInvulnerable(true);
            activeBoss.SetBossTransforming(true);
            activeBoss.SetBossPhase2Visual(
                true,
                eliteCfg != null ? eliteCfg.AuraSprite : null,
                eliteCfg != null ? eliteCfg.AuraMaterial : null);
            activeBoss.SetRuntimeSpeedMultiplier(BossPhase2SpeedMultiplier);

            GameEventBus.RaiseBossPhaseChanged(new BossPhaseChangedEvent(2, activeBoss.CurrentHp, activeBoss.MaxHp));
            GameEventBus.RaiseBossDialogue(
                new BossDialogueEvent(BossSpeakerName, DialogueBossPhase2, 5.0f, isPhase2Enraged: true));
        }

        private void ExecuteNextBossPattern()
        {
            if (activeBoss == null)
            {
                return;
            }

            BossPattern chosen;
            if (bossPhase >= 2)
            {
                switch (bossPatternCursor % 3)
                {
                    case 0:
                        chosen = BossPattern.ShadowDash;
                        break;
                    case 1:
                        chosen = BossPattern.AbyssalBarrage;
                        break;
                    default:
                        chosen = BossPattern.Slam;
                        break;
                }
            }
            else
            {
                chosen = (bossPatternCursor % 2 == 0) ? BossPattern.Slam : BossPattern.ShadowSpread;
            }

            // Guarantee consecutive boss attacks never duplicate blindly if sequence overlaps
            if (chosen == lastBossPattern && bossPhase >= 2)
            {
                chosen = BossPattern.AbyssalBarrage;
            }

            bossPatternCursor++;
            lastBossPattern = chosen;

            switch (chosen)
            {
                case BossPattern.ShadowSpread:
                    FireBossShadowSpread(count: 5, arcDeg: 76f, speed: 8.4f, damage: 20, phase2Visual: false);
                    bossTelegraphCooldown = 4.8f;
                    break;
                case BossPattern.ShadowDash:
                {
                    Vector3 bossPos3 = activeBoss.transform.position;
                    Vector2 bossPos2 = new Vector2(bossPos3.x, bossPos3.y);
                    Vector2 toPlayer = ResolvePlayerPosition() - bossPos2;
                    bossDashDirection = toPlayer.sqrMagnitude > 1e-4f ? toPlayer.normalized : Vector2.right;
                    bossDashWindup = true;
                    bossDashWindupTimer = 0.55f;
                    break;
                }
                case BossPattern.AbyssalBarrage:
                    FireBossAbyssalRingAndAimed();
                    bossTelegraphCooldown = 3.0f;
                    break;
                default:
                    StartBossTelegraph(
                        bossPhase >= 2 ? Phase2BossTelegraphRadius : DefaultBossTelegraphRadius,
                        bossPhase >= 2 ? Phase2BossTelegraphDuration : DefaultBossTelegraphDuration,
                        bossPhase >= 2 ? Phase2BossTelegraphDamage : DefaultBossTelegraphDamage,
                        predictPlayerOffset: bossPhase >= 2);
                    break;
            }
        }

        private void StartBossTelegraph(
            float radius = DefaultBossTelegraphRadius,
            float duration = DefaultBossTelegraphDuration,
            int damage = DefaultBossTelegraphDamage,
            bool predictPlayerOffset = false)
        {
            Vector3 bossPos3 = activeBoss.transform.position;
            Vector2 bossPos2 = new Vector2(bossPos3.x, bossPos3.y);
            Vector2 playerPos = ResolvePlayerPosition();
            bossTelegraphCenter = predictPlayerOffset
                ? Vector2.Lerp(bossPos2, playerPos, 0.65f)
                : bossPos2;
            bossTelegraphRadiusActive = Mathf.Max(1.0f, radius);
            bossTelegraphDurationActive = Mathf.Max(0.3f, duration);
            bossTelegraphDamageActive = Mathf.Max(1, damage);
            bossTelegraphActive = true;
            bossTelegraphElapsed = 0f;
            bossTelegraphCooldown = bossPhase >= 2 ? 3.1f : DefaultBossTelegraphCooldown;
            GameEventBus.RaiseBossTelegraphChanged(
                new BossTelegraphStateEvent(true, 0f, bossTelegraphCenter, bossTelegraphRadiusActive));
        }

        /// <summary>
        /// Forces the run clock to <paramref name="seconds"/> for deterministic headless verification
        /// (clamped &gt;= 0). Evaluates milestone conditions on the subsequent <see cref="TickWave"/> step.
        /// </summary>
        public void SetElapsedSecondsForTest(float seconds)
        {
            elapsedSeconds = Mathf.Max(0f, seconds);
            lastReportedWholeSecond = Mathf.FloorToInt(elapsedSeconds);
        }

        /// <inheritdoc />
        public void OnRunReset()
        {
            ResetRun();
        }

        /// <summary>
        /// Resets elapsed clock (<c>00:00</c>), milestone flags, Boss state, and wave variant cleanly for a fresh run.
        /// </summary>
        public void ResetRun()
        {
            EnsureInitialized();
            elapsedSeconds = 0f;
            lastReportedWholeSecond = 0;
            spawnCooldownTimer = ResolveDirectorConfig().BaseSpawnInterval;
            openerSpawned = false;
            elite1Spawned = false;
            elite2Spawned = false;
            elite3Spawned = false;
            bossSpawned = false;
            isBossActive = false;
            victoryTriggered = false;
            waveStopped = false;
            activeBoss = null;
            activeBossGeneration = 0u;
            lastReportedBossHp = -1f;
            if (bossTelegraphActive)
            {
                GameEventBus.RaiseBossTelegraphChanged(
                    new BossTelegraphStateEvent(false, 0f, bossTelegraphCenter, DefaultBossTelegraphRadius));
            }

            bossTelegraphActive = false;
            bossTelegraphElapsed = 0f;
            bossTelegraphDurationActive = DefaultBossTelegraphDuration;
            bossTelegraphRadiusActive = DefaultBossTelegraphRadius;
            bossTelegraphDamageActive = DefaultBossTelegraphDamage;
            bossTelegraphCooldown = 5.0f;

            currentPlayerLevel = 1;
            currentPaceTier = 1;
            adminPinnedLevelFloor = 0;
            tier1DialogueSent = false;
            bossPhase = 1;
            bossTransforming = false;
            bossTransformTimer = 0f;
            bossDashWindup = false;
            bossDashActive = false;
            bossDashWindupTimer = 0f;
            bossDashActiveTimer = 0f;
            bossPatternCursor = 0;
            lastBossPattern = BossPattern.ShadowSpread;

            hasPlayerMoveAnchor = false;
            stationarySeconds = 0f;
            if (shadowHazardActive)
            {
                GameEventBus.RaiseShadowHazardChanged(new ShadowHazardStateEvent(false, 0f, shadowHazardCenter, shadowHazardRadius));
            }

            shadowHazardActive = false;
            shadowHazardElapsed = 0f;
            periodicShadowHazardCooldown = 10.5f;
            enemyOrbCooldown = 4.2f;
            ReleaseAllEnemyOrbs();

            totalSpawnedCount = 0;

            SelectNextVariant();
            ScheduleSwarmRushIfEnabled();

            GameEventBus.RaiseWaveClockUpdated(
                new WaveClockUpdatedEvent(0f, ResolveDirectorConfig().RunTargetDurationSeconds));
            GameEventBus.RaiseBossPhaseChanged(new BossPhaseChangedEvent(1, 1f, 1f));
        }

        private void SpawnOpenerWave()
        {
            if (poolService == null || !poolService.IsInitialized)
            {
                return;
            }

            for (int i = 0; i < 2; i++)
            {
                if (!TrySpawnRegularEnemy(
                    ResolveSkeletonConfig(),
                    WaveDirectorConfigSO.DefaultSkeletonBaseHp,
                    WaveDirectorConfigSO.DefaultOpenerMinRadius,
                    WaveDirectorConfigSO.DefaultOpenerMaxRadius))
                {
                    return;
                }
            }

            for (int i = 0; i < 2; i++)
            {
                if (!TrySpawnRegularEnemy(
                    ResolveBatConfig(),
                    WaveDirectorConfigSO.DefaultBatBaseHp,
                    WaveDirectorConfigSO.DefaultOpenerMinRadius,
                    WaveDirectorConfigSO.DefaultOpenerMaxRadius))
                {
                    return;
                }
            }
        }

        private void SpawnRegularWaveBatch()
        {
            if (poolService == null || !poolService.IsInitialized)
            {
                return;
            }

            WaveDirectorConfigSO cfg = ResolveDirectorConfig();
            int batch = ComputeSpawnBatchSize(elapsedSeconds);

            for (int i = 0; i < batch; i++)
            {
                EnemyConfigSO chosen = SelectRegularEnemyConfig(out float baseHp);
                if (!TrySpawnRegularEnemy(chosen, baseHp, cfg.SpawnRingMinRadius, cfg.SpawnRingMaxRadius))
                {
                    // Non-retry at 115 regular cap (ADR-0002 / Control Manifest)
                    return;
                }
            }
        }

        private bool TrySpawnRegularEnemy(EnemyConfigSO config, float fallbackBaseHp, float ringMin, float ringMax)
        {
            if (poolService == null || !poolService.IsInitialized)
            {
                return false;
            }

            Vector2 playerPos = ResolvePlayerPosition();
            GetArenaHalfExtents(out float halfW, out float halfH);
            WaveDirectorConfigSO cfg = ResolveDirectorConfig();

            if (!TrySampleValidSpawnPosition(
                playerPos,
                halfW,
                halfH,
                cfg.ArenaMargin,
                ringMin,
                ringMax,
                cfg.MinSafeSpawnDistance,
                out Vector2 spawnPos))
            {
                return false;
            }

            if (!poolService.TryAcquireEnemy(
                spawnPos,
                isPriority: false,
                cameraCenter: playerPos,
                out PoolHandle _,
                out PooledEnemy enemy,
                enemyConfig: config))
            {
                return false;
            }

            if (enemy != null)
            {
                float rawBaseHp = config != null ? config.MaxHp : fallbackBaseHp;
                GetPaceMultipliers(
                    currentPaceTier,
                    currentPlayerLevel,
                    activeMonsterPacingProfile,
                    out _,
                    out float paceHpMult,
                    out float paceSpeedMult,
                    out float paceKnockbackScale);
                int scaledHp = ComputeScaledEnemyHp(rawBaseHp * paceHpMult, elapsedSeconds / 60f, cfg.HpGrowthPerMinute);
                enemy.SetScaledMaxHp(scaledHp);
                enemy.SetRuntimeSpeedMultiplier(paceSpeedMult);
                enemy.SetKnockbackScaleOverride(paceKnockbackScale);
                totalSpawnedCount++;
            }

            return true;
        }

        private bool TrySpawnPriorityEnemy(EnemyConfigSO config, float fallbackBaseHp, bool isBoss)
        {
            if (poolService == null || !poolService.IsInitialized)
            {
                return false;
            }

            Vector2 playerPos = ResolvePlayerPosition();
            GetArenaHalfExtents(out float halfW, out float halfH);
            WaveDirectorConfigSO cfg = ResolveDirectorConfig();

            if (!TrySampleValidSpawnPosition(
                playerPos,
                halfW,
                halfH,
                cfg.ArenaMargin,
                cfg.SpawnRingMinRadius,
                cfg.SpawnRingMaxRadius,
                cfg.MinSafeSpawnDistance,
                out Vector2 spawnPos))
            {
                return false;
            }

            if (!poolService.TryAcquireEnemy(
                spawnPos,
                isPriority: true,
                cameraCenter: playerPos,
                out PoolHandle _,
                out PooledEnemy enemy,
                enemyConfig: config))
            {
                return false;
            }

            if (enemy != null)
            {
                float rawBaseHp = config != null ? config.MaxHp : fallbackBaseHp;
                float scalingMinutes = isBoss
                    ? (cfg.RunTargetDurationSeconds / 60f)
                    : (elapsedSeconds / 60f);
                int scaledHp = ComputeScaledEnemyHp(rawBaseHp, scalingMinutes, cfg.HpGrowthPerMinute);
                enemy.SetScaledMaxHp(scaledHp);
                totalSpawnedCount++;

                if (isBoss)
                {
                    activeBoss = enemy;
                    activeBossGeneration = enemy.GenerationId;
                    lastReportedBossHp = scaledHp;
                    bossPhase = 1;
                    bossTransforming = false;
                    bossTransformTimer = 0f;
                    bossDashWindup = false;
                    bossDashActive = false;
                    bossPatternCursor = 0;
                    lastBossPattern = BossPattern.ShadowSpread;
                    bossTelegraphActive = false;
                    bossTelegraphElapsed = 0f;
                    bossTelegraphDurationActive = DefaultBossTelegraphDuration;
                    bossTelegraphRadiusActive = DefaultBossTelegraphRadius;
                    bossTelegraphDamageActive = DefaultBossTelegraphDamage;
                    bossTelegraphCooldown = 4.6f;
                    GameEventBus.RaiseBossSpawned(
                        new BossSpawnedEvent(EnemyType.LordOfShadows, spawnPos, scaledHp, scaledHp));
                    GameEventBus.RaiseBossPhaseChanged(new BossPhaseChangedEvent(1, scaledHp, scaledHp));
                    GameEventBus.RaiseBossHpChanged(new BossHpChangedEvent(scaledHp, scaledHp));
                    GameEventBus.RaiseBossDialogue(
                        new BossDialogueEvent(BossSpeakerName, DialogueBossSpawn, 5.0f, isPhase2Enraged: false));
                }
            }

            return true;
        }

        private EnemyConfigSO SelectRegularEnemyConfig(out float fallbackBaseHp)
        {
            WaveDirectorConfigSO cfg = ResolveDirectorConfig();
            bool ghoulUnlocked = ResolveFeatureFlags().PumpkinGhoulEnabled &&
                                 elapsedSeconds >= cfg.PumpkinGhoulStartSeconds;

            float ghoulShare = ghoulUnlocked
                ? (currentVariant != null ? currentVariant.LatePumpkinGhoulShare : 0.22f)
                : 0f;

            float roll = UnityEngine.Random.value;
            if (ghoulUnlocked && roll < ghoulShare)
            {
                fallbackBaseHp = WaveDirectorConfigSO.DefaultPumpkinGhoulBaseHp;
                return ResolvePumpkinGhoulConfig();
            }

            float batShare = currentVariant != null ? currentVariant.EarlyBatShare : 0.45f;
            float adjustedRoll = (roll - ghoulShare) / Mathf.Max(0.01f, 1f - ghoulShare);
            if (adjustedRoll < batShare)
            {
                fallbackBaseHp = WaveDirectorConfigSO.DefaultBatBaseHp;
                return ResolveBatConfig();
            }

            fallbackBaseHp = WaveDirectorConfigSO.DefaultSkeletonBaseHp;
            return ResolveSkeletonConfig();
        }

        private void HandleEnemyKilled(EnemyKilledEvent evt)
        {
            if (victoryTriggered || evt.Type != EnemyType.LordOfShadows)
            {
                return;
            }

            if (activeBoss != null &&
                !activeBoss.IsDead &&
                !activeBoss.IsPooled &&
                activeBoss.GenerationId == activeBossGeneration)
            {
                return;
            }

            if (bossTelegraphActive)
            {
                bossTelegraphActive = false;
                bossTelegraphElapsed = 0f;
                GameEventBus.RaiseBossTelegraphChanged(
                    new BossTelegraphStateEvent(false, 0f, bossTelegraphCenter, DefaultBossTelegraphRadius));
            }

            if (shadowHazardActive)
            {
                shadowHazardActive = false;
                shadowHazardElapsed = 0f;
                GameEventBus.RaiseShadowHazardChanged(new ShadowHazardStateEvent(false, 0f, shadowHazardCenter, shadowHazardRadius));
            }

            ReleaseAllEnemyOrbs();
            activeBoss = null;
            isBossActive = false;
            bossDashWindup = false;
            bossDashActive = false;
            bossTransforming = false;
            GameEventBus.RaiseBossHpChanged(new BossHpChangedEvent(0f, 1f));
            TriggerVictoryOutcome();
        }

        private void HandleRunResetEvent()
        {
            if (registeredLifecycleController != null)
            {
                return;
            }

            ResetRun();
        }

        private void TriggerVictoryOutcome()
        {
            if (victoryTriggered)
            {
                return;
            }

            victoryTriggered = true;
            waveStopped = true;
            isBossActive = false;
            if (bossTelegraphActive)
            {
                bossTelegraphActive = false;
                bossTelegraphElapsed = 0f;
                GameEventBus.RaiseBossTelegraphChanged(
                    new BossTelegraphStateEvent(false, 0f, bossTelegraphCenter, bossTelegraphRadiusActive));
            }
            if (shadowHazardActive)
            {
                shadowHazardActive = false;
                shadowHazardElapsed = 0f;
                GameEventBus.RaiseShadowHazardChanged(
                    new ShadowHazardStateEvent(false, 0f, shadowHazardCenter, shadowHazardRadius));
            }
            ReleaseAllEnemyOrbs();
            bossDashWindup = false;
            bossDashActive = false;
            bossTransforming = false;
            runStateManager?.TriggerVictory();
            GameEventBus.RaiseVictoryTriggered();
        }

        private void EvaluatePaceTierEscalation()
        {
            int effectiveLevelForTier = currentPlayerLevel > adminPinnedLevelFloor ? currentPlayerLevel : 1;
            int targetTier = ComputePaceTier(elapsedSeconds, effectiveLevelForTier);
            if (targetTier <= currentPaceTier)
            {
                return;
            }

            currentPaceTier = targetTier;
            GetPaceTierPresentation(currentPaceTier, out string tierTitle, out string dialogue);

            GameEventBus.RaisePaceTierChanged(
                new PaceTierChangedEvent(currentPaceTier, tierTitle, elapsedSeconds, currentPlayerLevel));
            GameEventBus.RaiseBossDialogue(
                new BossDialogueEvent(BossSpeakerName, dialogue, 4.8f, isPhase2Enraged: false));
        }

        private void TickAntiCampingAndOrbs(float dt)
        {
            Vector2 playerPos = ResolvePlayerPosition();
            if (!hasPlayerMoveAnchor)
            {
                hasPlayerMoveAnchor = true;
                playerMoveAnchor = playerPos;
            }
            else if ((playerPos - playerMoveAnchor).sqrMagnitude >= 0.90f * 0.90f)
            {
                playerMoveAnchor = playerPos;
                stationarySeconds = 0f;
            }
            else if (!bossTelegraphActive && !bossDashWindup && !bossTransforming)
            {
                stationarySeconds += dt;
            }

            if (shadowHazardActive)
            {
                shadowHazardElapsed += dt;
                if (shadowHazardElapsed < shadowHazardDuration)
                {
                    GameEventBus.RaiseShadowHazardChanged(
                        new ShadowHazardStateEvent(
                            true,
                            Mathf.Clamp01(shadowHazardElapsed / shadowHazardDuration),
                            shadowHazardCenter,
                            shadowHazardRadius));
                }
                else
                {
                    if ((playerPos - shadowHazardCenter).sqrMagnitude <= shadowHazardRadius * shadowHazardRadius)
                    {
                        ResolveHealthService()?.ApplyPlayerHit(shadowHazardDamage, isTelegraphedBossHit: false);
                    }

                    shadowHazardActive = false;
                    shadowHazardElapsed = 0f;
                    stationarySeconds = 0f;
                    periodicShadowHazardCooldown = currentPaceTier >= 4 ? 6.0f : (currentPaceTier == 3 ? 8.5f : 11.5f);
                    GameEventBus.RaiseShadowHazardChanged(
                        new ShadowHazardStateEvent(false, 1f, shadowHazardCenter, shadowHazardRadius));
                }
            }
            else if (currentPaceTier >= 2 || isBossActive)
            {
                periodicShadowHazardCooldown -= dt;
                float stationaryThreshold = isBossActive
                    ? 2.2f
                    : (currentPaceTier >= 4 ? 1.5f : (currentPaceTier == 3 ? 2.0f : 2.6f));
                if (stationarySeconds >= stationaryThreshold || periodicShadowHazardCooldown <= 0f)
                {
                    shadowHazardCenter = playerPos;
                    shadowHazardRadius = 2.2f;
                    shadowHazardDuration = currentPaceTier >= 4 ? 0.95f : (currentPaceTier == 3 ? 1.05f : 1.20f);
                    shadowHazardDamage = 18 + (currentPaceTier * 4);
                    shadowHazardElapsed = 0f;
                    shadowHazardActive = true;
                    stationarySeconds = 0f;
                    GameEventBus.RaiseShadowHazardChanged(
                        new ShadowHazardStateEvent(true, 0f, shadowHazardCenter, shadowHazardRadius));
                }
            }

            if (!isBossActive && currentPaceTier >= 3 && poolService != null && poolService.IsInitialized)
            {
                enemyOrbCooldown -= dt;
                if (enemyOrbCooldown <= 0f)
                {
                    enemyOrbCooldown = currentPaceTier >= 4 ? 3.2f : 4.2f;
                    FireRegularWaveShadowVolley(playerPos);
                }
            }
        }

        private void FireRegularWaveShadowVolley(Vector2 playerPos)
        {
            int count = poolService.GetActiveEnemiesNonAlloc(enemyScanBuffer);
            PooledEnemy shooter = null;
            float bestDistSqr = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                PooledEnemy e = enemyScanBuffer[i];
                if (e == null || e.IsDead || e.IsPooled || e.EnemyType == EnemyType.LordOfShadows)
                {
                    continue;
                }

                Vector3 p3 = e.transform.position;
                float d2 = (new Vector2(p3.x, p3.y) - playerPos).sqrMagnitude;
                if (d2 >= 20f && d2 <= 210f && d2 < bestDistSqr)
                {
                    bestDistSqr = d2;
                    shooter = e;
                }
            }

            if (shooter == null)
            {
                return;
            }

            Vector3 sPos3 = shooter.transform.position;
            Vector2 origin = new Vector2(sPos3.x, sPos3.y);
            Vector2 dir = (playerPos - origin).sqrMagnitude > 1e-4f ? (playerPos - origin).normalized : Vector2.right;
            int volleyCount = currentPaceTier >= 4 ? 3 : 1;
            float baseAngle = Mathf.Atan2(dir.y, dir.x);
            float spreadRad = 18f * Mathf.Deg2Rad;
            for (int k = 0; k < volleyCount; k++)
            {
                float offset = volleyCount == 1 ? 0f : (k - 1) * spreadRad;
                Vector2 vDir = new Vector2(Mathf.Cos(baseAngle + offset), Mathf.Sin(baseAngle + offset));
                SpawnEnemyOrb(origin, vDir * 7.5f, 16 + currentPaceTier * 2, 0.35f, 3.8f, enragedColor: false);
            }
        }

        private void FireBossShadowSpread(int count, float arcDeg, float speed, int damage, bool phase2Visual)
        {
            if (activeBoss == null)
            {
                return;
            }

            Vector3 bossPos3 = activeBoss.transform.position;
            Vector2 origin = new Vector2(bossPos3.x, bossPos3.y);
            Vector2 toPlayer = ResolvePlayerPosition() - origin;
            float baseAngle = toPlayer.sqrMagnitude > 1e-4f ? Mathf.Atan2(toPlayer.y, toPlayer.x) : 0f;
            float halfArc = (arcDeg * Mathf.Deg2Rad) * 0.5f;
            int safeCount = Mathf.Max(1, count);

            for (int i = 0; i < safeCount; i++)
            {
                float t = safeCount == 1 ? 0.5f : (float)i / (safeCount - 1);
                float angle = baseAngle + Mathf.Lerp(-halfArc, halfArc, t);
                Vector2 dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                SpawnEnemyOrb(origin, dir * speed, damage, 0.40f, 4.2f, phase2Visual);
            }
        }

        private void FireBossAbyssalRingAndAimed()
        {
            if (activeBoss == null)
            {
                return;
            }

            Vector3 bossPos3 = activeBoss.transform.position;
            Vector2 origin = new Vector2(bossPos3.x, bossPos3.y);
            const int ringCount = 10;
            for (int i = 0; i < ringCount; i++)
            {
                float angle = (TwoPi / ringCount) * i;
                Vector2 dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                SpawnEnemyOrb(origin, dir * 8.2f, 22, 0.40f, 4.2f, enragedColor: true);
            }

            FireBossShadowSpread(count: 3, arcDeg: 34f, speed: 9.8f, damage: 24, phase2Visual: true);
        }

        private void SpawnEnemyOrb(Vector2 origin, Vector2 velocity, int damage, float hitRadius, float lifetime, bool enragedColor)
        {
            EnsureOrbPoolInitialized();
            for (int i = 0; i < enemyOrbPool.Length; i++)
            {
                if (!enemyOrbPool[i].Active)
                {
                    enemyOrbPool[i].Active = true;
                    enemyOrbPool[i].Position = origin;
                    enemyOrbPool[i].Velocity = velocity;
                    enemyOrbPool[i].RemainingLife = lifetime;
                    enemyOrbPool[i].HitRadius = hitRadius;
                    enemyOrbPool[i].Damage = damage;

                    if (enemyOrbPool[i].Go != null)
                    {
                        enemyOrbPool[i].Go.transform.position = new Vector3(origin.x, origin.y, 0f);
                        enemyOrbPool[i].Go.transform.localScale = new Vector3(enragedColor ? 0.85f : 0.72f, enragedColor ? 0.85f : 0.72f, 1f);
                        enemyOrbPool[i].Go.SetActive(true);
                    }

                    if (enemyOrbPool[i].Renderer != null)
                    {
                        enemyOrbPool[i].Renderer.color = enragedColor
                            ? new Color(1.0f, 0.24f, 0.42f, 1.0f)
                            : new Color(0.80f, 0.30f, 1.0f, 1.0f);
                        enemyOrbPool[i].Renderer.enabled = true;
                    }

                    return;
                }
            }
        }

        private void TickEnemyOrbs(float dt)
        {
            Vector2 playerPos = ResolvePlayerPosition();
            GetArenaHalfExtents(out float halfW, out float halfH);
            float boundX = halfW + 1.5f;
            float boundY = halfH + 1.5f;
            const float playerBodyRadius = 0.45f;

            for (int i = 0; i < enemyOrbPool.Length; i++)
            {
                if (!enemyOrbPool[i].Active)
                {
                    continue;
                }

                enemyOrbPool[i].RemainingLife -= dt;
                Vector2 nextPos = enemyOrbPool[i].Position + (enemyOrbPool[i].Velocity * dt);
                enemyOrbPool[i].Position = nextPos;

                if (enemyOrbPool[i].Go != null)
                {
                    enemyOrbPool[i].Go.transform.position = new Vector3(nextPos.x, nextPos.y, 0f);
                    enemyOrbPool[i].Go.transform.Rotate(0f, 0f, 360f * dt);
                }

                float hitDist = enemyOrbPool[i].HitRadius + playerBodyRadius;
                bool hitPlayer = (nextPos - playerPos).sqrMagnitude <= hitDist * hitDist;
                bool expired = enemyOrbPool[i].RemainingLife <= 0f ||
                               Mathf.Abs(nextPos.x) > boundX ||
                               Mathf.Abs(nextPos.y) > boundY;

                if (hitPlayer)
                {
                    ResolveHealthService()?.ApplyPlayerHit(enemyOrbPool[i].Damage, isTelegraphedBossHit: false);
                }

                if (hitPlayer || expired)
                {
                    enemyOrbPool[i].Active = false;
                    if (enemyOrbPool[i].Renderer != null)
                    {
                        enemyOrbPool[i].Renderer.enabled = false;
                    }

                    if (enemyOrbPool[i].Go != null)
                    {
                        enemyOrbPool[i].Go.SetActive(false);
                    }
                }
            }
        }

        private void EnsureOrbPoolInitialized()
        {
            if (orbPoolInitialized)
            {
                return;
            }

            orbPoolInitialized = true;
            WaveDirectorConfigSO cfg = ResolveDirectorConfig();
            Sprite orbSprite = cfg.ShadowOrbSprite;
            if (orbSprite == null)
            {
                orbSprite = CreateFallbackOrbSprite();
            }

            Material orbMat = cfg.ShadowOrbMaterial;
            if (orbMat == null)
            {
                EnemyConfigSO bat = ResolveBatConfig();
                orbMat = bat != null ? bat.DefaultMaterial : null;
            }

            Transform existingContainer = transform.Find("EnemyOrbPoolRoot");
            if (existingContainer == null)
            {
                var containerGo = new GameObject("EnemyOrbPoolRoot");
                containerGo.transform.SetParent(transform, false);
                enemyOrbContainer = containerGo.transform;
            }
            else
            {
                enemyOrbContainer = existingContainer;
            }

            for (int i = 0; i < enemyOrbPool.Length; i++)
            {
                var orbGo = new GameObject("ShadowOrb_" + i);
                orbGo.transform.SetParent(enemyOrbContainer, false);
                orbGo.SetActive(false);

                var sr = orbGo.AddComponent<SpriteRenderer>();
                sr.sprite = orbSprite;
                if (orbMat != null)
                {
                    sr.sharedMaterial = orbMat;
                }

                sr.sortingOrder = 8;
                sr.enabled = false;

                enemyOrbPool[i].Active = false;
                enemyOrbPool[i].Go = orbGo;
                enemyOrbPool[i].Renderer = sr;
            }
        }

        private Sprite CreateFallbackOrbSprite()
        {
            if (ownedOrbSprite != null)
            {
                return ownedOrbSprite;
            }

            ownedOrbTexture = new Texture2D(16, 16, TextureFormat.RGBA32, mipChain: false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };

            var pixels = new Color32[16 * 16];
            for (int y = 0; y < 16; y++)
            {
                for (int x = 0; x < 16; x++)
                {
                    float dx = x - 7.5f;
                    float dy = y - 7.5f;
                    float d2 = dx * dx + dy * dy;
                    if (d2 <= 12f)
                    {
                        pixels[y * 16 + x] = new Color32(255, 240, 245, 255);
                    }
                    else if (d2 <= 36f)
                    {
                        pixels[y * 16 + x] = new Color32(255, 255, 255, 235);
                    }
                    else
                    {
                        pixels[y * 16 + x] = new Color32(0, 0, 0, 0);
                    }
                }
            }

            ownedOrbTexture.SetPixels32(pixels);
            ownedOrbTexture.Apply(false, false);
            ownedOrbSprite = Sprite.Create(ownedOrbTexture, new Rect(0f, 0f, 16f, 16f), new Vector2(0.5f, 0.5f), 16f);
            return ownedOrbSprite;
        }

        private void ReleaseAllEnemyOrbs()
        {
            for (int i = 0; i < enemyOrbPool.Length; i++)
            {
                enemyOrbPool[i].Active = false;
                if (enemyOrbPool[i].Renderer != null)
                {
                    enemyOrbPool[i].Renderer.enabled = false;
                }

                if (enemyOrbPool[i].Go != null)
                {
                    enemyOrbPool[i].Go.SetActive(false);
                }
            }
        }

        private void HandleXpChanged(XpChangedEvent evt)
        {
            int nextLevel = Mathf.Max(1, evt.CurrentLevel);
            if (nextLevel != currentPlayerLevel)
            {
                currentPlayerLevel = nextLevel;
            }
        }

        private void EnsureInitialized()
        {
            if (isInitialized)
            {
                return;
            }

            ResolveDependencies();
            RebuildVariants();
            EnsureOrbPoolInitialized();
            isInitialized = true;
            ResetRun();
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

            ResolveHealthService();
        }

        private IHealthDamageService ResolveHealthService()
        {
            if (healthService != null && (!(healthService is Object unityObj) || unityObj != null))
            {
                return healthService;
            }

            healthService = null;
            if (healthServiceBehaviour != null && healthServiceBehaviour is IHealthDamageService explicitHealth)
            {
                healthService = explicitHealth;
                return healthService;
            }

            healthService = Object.FindAnyObjectByType<HealthDamageService>();
            return healthService;
        }

        private void RebuildVariants()
        {
            for (int i = ownedRuntimeVariants.Count - 1; i >= 0; i--)
            {
                if (ownedRuntimeVariants[i] != null)
                {
                    DestroyRuntimeAsset(ownedRuntimeVariants[i]);
                }
            }

            ownedRuntimeVariants.Clear();
            activeVariants.Clear();
            if (waveVariants != null)
            {
                for (int i = 0; i < waveVariants.Length; i++)
                {
                    if (waveVariants[i] != null)
                    {
                        activeVariants.Add(waveVariants[i]);
                    }
                }
            }

            if (activeVariants.Count == 0)
            {
                AddOwnedVariant(WaveVariantConfigSO.CreateStandardNightFallback());
                AddOwnedVariant(WaveVariantConfigSO.CreateBatSwarmFallback());
                AddOwnedVariant(WaveVariantConfigSO.CreateBoneLegionFallback());
            }
        }

        private void AddOwnedVariant(WaveVariantConfigSO variant)
        {
            activeVariants.Add(variant);
            ownedRuntimeVariants.Add(variant);
        }

        private void SelectNextVariant()
        {
            if (activeVariants.Count == 0)
            {
                currentVariant = null;
                return;
            }

            currentVariant = activeVariants[variantCursor % activeVariants.Count];
            variantCursor++;
        }

        private void ScheduleSwarmRushIfEnabled()
        {
            rushCompletedThisRun = false;
            rushRemainingSeconds = 0f;
            rushScheduledThisRun = currentVariant != null && currentVariant.SwarmRushEnabled;
            rushTriggerSeconds = rushScheduledThisRun ? UnityEngine.Random.Range(120f, 340f) : 0f;
        }

        private WaveDirectorConfigSO ResolveDirectorConfig()
        {
            if (directorConfig != null)
            {
                return directorConfig;
            }

            if (ownedRuntimeDirectorConfig == null)
            {
                ownedRuntimeDirectorConfig = WaveDirectorConfigSO.CreateRuntimeDefault();
            }

            return ownedRuntimeDirectorConfig;
        }

        private RunFeatureFlags ResolveFeatureFlags()
        {
            if (featureFlags == null)
            {
                if (ownedRuntimeFeatureFlags == null)
                {
                    ownedRuntimeFeatureFlags = RunFeatureFlags.CreateRuntimeInstance();
                }

                return ownedRuntimeFeatureFlags;
            }

            return featureFlags;
        }

        private EnemyConfigSO ResolveBatConfig()
        {
            EnemyConfigSO cfg = ResolveDirectorConfig().BatConfig;
            if (cfg != null)
            {
                return cfg;
            }

            if (batRuntimeConfig == null)
            {
                batRuntimeConfig = EnemyConfigSO.CreateRuntimeInstance(
                    EnemyType.Bat,
                    WaveDirectorConfigSO.DefaultBatBaseHp,
                    4.2f,
                    10,
                    2,
                    false);
                ownedFallbackEnemyConfigs.Add(batRuntimeConfig);
            }

            return batRuntimeConfig;
        }

        private EnemyConfigSO ResolveSkeletonConfig()
        {
            EnemyConfigSO cfg = ResolveDirectorConfig().SkeletonConfig;
            if (cfg != null)
            {
                return cfg;
            }

            if (skeletonRuntimeConfig == null)
            {
                skeletonRuntimeConfig = EnemyConfigSO.CreateRuntimeInstance(
                    EnemyType.Skeleton,
                    WaveDirectorConfigSO.DefaultSkeletonBaseHp,
                    3.0f,
                    15,
                    3,
                    false);
                ownedFallbackEnemyConfigs.Add(skeletonRuntimeConfig);
            }

            return skeletonRuntimeConfig;
        }

        private EnemyConfigSO ResolvePumpkinGhoulConfig()
        {
            EnemyConfigSO cfg = ResolveDirectorConfig().PumpkinGhoulConfig;
            if (cfg != null)
            {
                return cfg;
            }

            if (pumpkinRuntimeConfig == null)
            {
                pumpkinRuntimeConfig = EnemyConfigSO.CreateRuntimeInstance(
                    EnemyType.PumpkinGhoul,
                    WaveDirectorConfigSO.DefaultPumpkinGhoulBaseHp,
                    2.2f,
                    20,
                    6,
                    false);
                ownedFallbackEnemyConfigs.Add(pumpkinRuntimeConfig);
            }

            return pumpkinRuntimeConfig;
        }

        private EnemyConfigSO ResolveEliteConfig()
        {
            EnemyConfigSO cfg = ResolveDirectorConfig().EliteConfig;
            if (cfg != null)
            {
                return cfg;
            }

            if (eliteRuntimeConfig == null)
            {
                eliteRuntimeConfig = EnemyConfigSO.CreateRuntimeInstance(
                    EnemyType.ElitePumpkinLord,
                    WaveDirectorConfigSO.DefaultEliteBaseHp,
                    3.4f,
                    25,
                    25,
                    true);
                ownedFallbackEnemyConfigs.Add(eliteRuntimeConfig);
            }

            return eliteRuntimeConfig;
        }

        private EnemyConfigSO ResolveBossConfig()
        {
            EnemyConfigSO cfg = ResolveDirectorConfig().BossConfig;
            if (cfg != null)
            {
                return cfg;
            }

            if (bossRuntimeConfig == null)
            {
                bossRuntimeConfig = EnemyConfigSO.CreateRuntimeInstance(
                    EnemyType.LordOfShadows,
                    WaveDirectorConfigSO.DefaultBossBaseHp,
                    3.2f,
                    25,
                    100,
                    true);
                ownedFallbackEnemyConfigs.Add(bossRuntimeConfig);
            }

            return bossRuntimeConfig;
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

        private static bool IsValidSpawnCandidate(
            Vector2 candidate,
            Vector2 playerPos,
            float safeHalfWidth,
            float safeHalfHeight,
            float minSafeDistSqr)
        {
            if (candidate.x < -safeHalfWidth || candidate.x > safeHalfWidth ||
                candidate.y < -safeHalfHeight || candidate.y > safeHalfHeight)
            {
                return false;
            }

            Vector2 delta = candidate - playerPos;
            return delta.sqrMagnitude >= minSafeDistSqr;
        }

        private void SubscribeBusEvents()
        {
            if (isSubscribed)
            {
                return;
            }

            GameEventBus.OnEnemyKilled -= HandleEnemyKilled;
            GameEventBus.OnEnemyKilled += HandleEnemyKilled;

            GameEventBus.OnRunReset -= HandleRunResetEvent;
            GameEventBus.OnRunReset += HandleRunResetEvent;

            GameEventBus.OnXpChanged -= HandleXpChanged;
            GameEventBus.OnXpChanged += HandleXpChanged;

            isSubscribed = true;
        }

        private void UnsubscribeBusEvents()
        {
            if (!isSubscribed)
            {
                return;
            }

            GameEventBus.OnEnemyKilled -= HandleEnemyKilled;
            GameEventBus.OnRunReset -= HandleRunResetEvent;
            GameEventBus.OnXpChanged -= HandleXpChanged;
            isSubscribed = false;
        }

        private void SyncCoordinatorRegistration(bool shouldRegister)
        {
            if (registeredCoordinator != null &&
                (!shouldRegister || !ReferenceEquals(registeredCoordinator, simulationCoordinator)))
            {
                registeredCoordinator.UnregisterWave(this);
                registeredCoordinator = null;
            }

            if (shouldRegister && simulationCoordinator != null && registeredCoordinator == null)
            {
                simulationCoordinator.RegisterWave(this);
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

        private void DestroyOwnedRuntimeAssets()
        {
            if (ownedRuntimeDirectorConfig != null)
            {
                DestroyRuntimeAsset(ownedRuntimeDirectorConfig);
                ownedRuntimeDirectorConfig = null;
            }

            if (ownedRuntimeFeatureFlags != null)
            {
                DestroyRuntimeAsset(ownedRuntimeFeatureFlags);
                ownedRuntimeFeatureFlags = null;
            }

            for (int i = ownedRuntimeVariants.Count - 1; i >= 0; i--)
            {
                if (ownedRuntimeVariants[i] != null)
                {
                    DestroyRuntimeAsset(ownedRuntimeVariants[i]);
                }
            }

            ownedRuntimeVariants.Clear();

            for (int i = ownedFallbackEnemyConfigs.Count - 1; i >= 0; i--)
            {
                if (ownedFallbackEnemyConfigs[i] != null)
                {
                    DestroyRuntimeAsset(ownedFallbackEnemyConfigs[i]);
                }
            }

            ownedFallbackEnemyConfigs.Clear();
            batRuntimeConfig = null;
            skeletonRuntimeConfig = null;
            pumpkinRuntimeConfig = null;
            eliteRuntimeConfig = null;
            bossRuntimeConfig = null;

            if (ownedOrbSprite != null)
            {
                DestroyRuntimeAsset(ownedOrbSprite);
                ownedOrbSprite = null;
            }

            if (ownedOrbTexture != null)
            {
                DestroyRuntimeAsset(ownedOrbTexture);
                ownedOrbTexture = null;
            }
        }

        private static void DestroyRuntimeAsset(Object asset)
        {
            if (Application.isPlaying)
            {
                Destroy(asset);
            }
            else
            {
                DestroyImmediate(asset);
            }
        }
    }

    internal static class WaveDirectorConfigFallbackExtensions
    {
        public static float EliteBaseHpForFallback(this WaveDirectorConfigSO _) => WaveDirectorConfigSO.DefaultEliteBaseHp;
    }
}
