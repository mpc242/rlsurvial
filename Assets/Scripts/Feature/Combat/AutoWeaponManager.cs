using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using LastSpark.Core.Health;
using LastSpark.Core.Lifecycle;
using LastSpark.Core.Progression;
using LastSpark.Core.Simulation;
using LastSpark.Core.State;
using LastSpark.Feature.Surge;
using LastSpark.Foundation.Config;
using LastSpark.Foundation.Events;
using LastSpark.Foundation.Movement;
using LastSpark.Foundation.Pooling;
using UnityEngine;
using Object = UnityEngine.Object;

namespace LastSpark.Feature.Combat
{
    /// <summary>
    /// Authoritative <see cref="IAutoWeaponService"/> implementation managing the <c>4+4</c> max-Lv3
    /// weapon/passive catalog, <c>RunFeatureFlags.VerticalSliceWeaponsEnabled</c> gating, exact
    /// scaling formulas (<c>effective_fire_interval &gt;= 0.18s</c>, <c>weapon_base_damage</c>,
    /// <c>synergy_empowered</c>), <c>FallbackDamageBonus</c> (<c>+0.08f</c> capped at <c>2.0f</c>),
    /// and per-weapon End-Run damage totals strictly via <see cref="DamageResult.ActualDamage"/>
    /// (<c>Story 6-1</c>, <c>TR-combat-001</c>, <c>TR-combat-002</c>, <c>ADR-0003</c>, <c>ADR-0006</c>).
    /// </summary>
    /// <remarks>
    /// Pre-allocates <c>List&lt;DraftCardDefinition&gt;(16)</c> and <c>Dictionary&lt;string, int&gt;(8)</c>
    /// buffers to keep draft candidate filtering and damage recording at <c>0 B</c> runtime GC.
    /// Carries zero mutable static state so Unity 6.6 skipped Domain Reload remains isolated.
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class AutoWeaponManager : MonoBehaviour, IAutoWeaponService, ICombatTickable, IRunLifecycleResettable
    {
        /// <summary>Maximum equipped weapons allowed per run (<c>4</c>).</summary>
        public const int MaxWeaponSlots = XpDraftService.MaxWeaponSlots;

        /// <summary>Maximum equipped passives allowed per run (<c>4</c>).</summary>
        public const int MaxPassiveSlots = XpDraftService.MaxPassiveSlots;

        /// <summary>Maximum upgrade level per weapon or passive (<c>3</c>).</summary>
        public const int MaxUpgradeLevel = DraftCardDefinition.DefaultMaxUpgradeLevel;

        /// <summary>Default additive damage increment per Fallback Damage card (<c>0.08f</c>).</summary>
        public const float FallbackDamageStep = XpDraftService.FallbackDamageStep;

        /// <summary>Hard ceiling on accumulated <see cref="FallbackDamageBonus"/> (<c>2.0f</c>).</summary>
        public const float MaxFallbackDamageBonus = XpDraftService.MaxFallbackDamageBonus;

        /// <summary>Default Surge additive damage bonus used when <see cref="LastBreathSurgeController"/> is not wired (<c>0.50f</c>).</summary>
        public const float DefaultSurgeDamageBonus = SurgeConfigSO.DefaultSurgeDamageBonus;

        /// <summary>Default Surge additive attack speed bonus used when <see cref="LastBreathSurgeController"/> is not wired (<c>0.50f</c>).</summary>
        public const float DefaultSurgeAttackSpeedBonus = SurgeConfigSO.DefaultSurgeAttackSpeedBonus;

        private const int CandidateBufferCapacity = 16;
        private const int LoadoutLedgerCapacity = 8;
        private const int OverlapBufferSize = 128;
        private const float RangeCheckEpsilon = 0.0001f;

        private const float LanternBoltSpeed = 14.0f;
        private const float LanternBoltMaxRange = 12.0f;
        private const float LanternBoltHitRadius = 0.35f;
        private const float LanternBoltLv2SpreadDeg = 6.0f;
        private const float LanternBoltLv3SpreadDeg = 10.0f;
        private const float LanternBoltSplitSearchRadius = 8.0f;

        private const float ReaperScytheOutboundSpeed = 10.0f;
        private const float ReaperScytheReturnSpeed = 13.5f;
        private const float ReaperScytheBaseRange = 7.0f;
        private const float ReaperScytheBaseHitRadius = 0.65f;
        private const float ReaperScytheLv2ScaleMultiplier = 1.25f;
        private const float ReaperScytheReturnCatchRadius = 0.5f;

        private const float EmberNovaLv1Radius = 3.2f;
        private const float EmberNovaLv2Radius = 4.0f;
        private const float EmberNovaDefaultKnockback = 0.4f;
        private const float EmberNovaDoubleWaveDelay = 0.18f;
        private const float EmberNovaPulseLifetime = 0.25f;

        private struct ActiveProjectileEntry
        {
            public PoolHandle Handle;
            public PooledProjectile Projectile;
        }

        private struct PendingSplitSpawn
        {
            public Vector2 ImpactPos;
            public EntityId ExcludedEnemyId;
            public bool IsSynergyEmpowered;
        }

        [Header("Data-Driven Catalog (Optional — Runtime Fallback Used If Empty)")]
        [SerializeField]
        private WeaponConfigSO[] weaponConfigs;

        [SerializeField]
        private PassiveConfigSO[] passiveConfigs;

        [SerializeField]
        private string startingWeaponId = WeaponConfigSO.LanternBoltId;

        [Header("Dependencies")]
        [SerializeField]
        private RunFeatureFlags featureFlags;

        [SerializeField]
        private MonoBehaviour healthServiceBehaviour;

        [SerializeField]
        private LastBreathSurgeController surgeController;

        [SerializeField]
        private RunLifecycleController runLifecycleController;

        [Header("Runtime Combat Dependencies (Story 6-2)")]
        [SerializeField]
        private ObjectPoolService poolService;

        [SerializeField]
        private SimulationCoordinator simulationCoordinator;

        [SerializeField]
        private RunStateManager runStateManager;

        [SerializeField]
        private PlayerMovement playerMovement;

        [SerializeField]
        private Transform playerTransform;

        [SerializeField]
        private XpDraftService xpDraftService;

        [SerializeField]
        private ArenaBounds arenaBounds;

        [SerializeField]
        private PumpkinOrbitRig pumpkinOrbitRig;

        private readonly List<WeaponConfigSO> activeWeaponCatalog = new List<WeaponConfigSO>(LoadoutLedgerCapacity);
        private readonly List<PassiveConfigSO> activePassiveCatalog = new List<PassiveConfigSO>(LoadoutLedgerCapacity);
        private readonly List<WeaponConfigSO> ownedRuntimeWeapons = new List<WeaponConfigSO>(LoadoutLedgerCapacity);
        private readonly List<PassiveConfigSO> ownedRuntimePassives = new List<PassiveConfigSO>(LoadoutLedgerCapacity);

        private readonly List<DraftCardDefinition> eligibleUpgradeBuffer = new List<DraftCardDefinition>(CandidateBufferCapacity);
        private readonly Dictionary<string, int> weaponLevels = new Dictionary<string, int>(LoadoutLedgerCapacity, StringComparer.Ordinal);
        private readonly Dictionary<string, int> passiveLevels = new Dictionary<string, int>(LoadoutLedgerCapacity, StringComparer.Ordinal);
        private readonly Dictionary<string, int> weaponDamageBreakdown = new Dictionary<string, int>(LoadoutLedgerCapacity, StringComparer.Ordinal);
        private readonly ReadOnlyDictionary<string, int> readOnlyDamageBreakdown;

        private readonly Collider2D[] targetingOverlapBuffer = new Collider2D[OverlapBufferSize];
        private readonly Collider2D[] projectileHitBuffer = new Collider2D[OverlapBufferSize];
        private readonly Collider2D[] splitSearchBuffer = new Collider2D[OverlapBufferSize];
        private readonly EntityId[] pulseHitScratchIds = new EntityId[OverlapBufferSize];
        private readonly ActiveProjectileEntry[] activeProjectiles = new ActiveProjectileEntry[PoolConfigSO.DefaultMaxActiveProjectiles];
        private readonly PendingSplitSpawn[] pendingSplitSpawns = new PendingSplitSpawn[PoolConfigSO.DefaultMaxActiveProjectiles];

        private IHealthDamageService healthService;
        private RunLifecycleController registeredLifecycleController;
        private SimulationCoordinator registeredCoordinator;
        private ContactFilter2D enemyContactFilter;
        private bool contactFilterInitialized;
        private bool ownsRuntimeFeatureFlags;
        private bool isInitialized;
        private bool isSubscribed;

        private int activeProjectileCount;
        private int pendingSplitCount;
        private float boltCooldownTimer;
        private float scytheCooldownTimer;
        private float novaCooldownTimer;
        private bool novaSecondWavePending;
        private float novaSecondWaveTimer;
        private PooledEnemy lastLanternTarget;

        private float fallbackDamageBonus;
        private float passiveDamageBonus;
        private float passiveAttackSpeedBonus;
        private float passiveMoveSpeedBonus;
        private float passiveMagnetBonus;
        private float passiveMaxHpBonus;
        private int passiveFlatArmor;
        private int adminMoveSpeedBonusStacks;
        private int adminAttackSpeedBonusStacks;
        private int adminMaxHpBonusStacks;
        private int adminFlatArmorBonusStacks;
        private int adminMagnetBonusStacks;

        private bool isSurgeActive;
        private float surgeDamageBonus;
        private float surgeAttackSpeedBonus;

        /// <summary>Raised whenever owned weapons, passives, or upgrade levels change.</summary>
        public event Action OnLoadoutChanged;

        /// <summary>Initializes pre-allocated read-only dictionary wrapper.</summary>
        public AutoWeaponManager()
        {
            readOnlyDamageBreakdown = new ReadOnlyDictionary<string, int>(weaponDamageBreakdown);
        }

        /// <inheritdoc />
        public int OwnedWeaponCount
        {
            get
            {
                EnsureInitialized();
                return weaponLevels.Count;
            }
        }

        /// <inheritdoc />
        public int OwnedPassiveCount
        {
            get
            {
                EnsureInitialized();
                return passiveLevels.Count;
            }
        }

        /// <inheritdoc />
        public float FallbackDamageBonus => fallbackDamageBonus;

        /// <summary>Number of +8% Run Damage bonus stacks currently active (<c>0..25</c>).</summary>
        public int FallbackDamageStacks => Mathf.Clamp(Mathf.RoundToInt(fallbackDamageBonus / FallbackDamageStep), 0, 25);

        /// <summary>Admin Tool extra Move Speed bonus stacks (<c>+10%/stack</c>, <c>0..10</c>).</summary>
        public int AdminMoveSpeedBonusStacks => adminMoveSpeedBonusStacks;

        /// <summary>Admin Tool extra Attack Speed bonus stacks (<c>+10%/stack</c>, <c>0..10</c>).</summary>
        public int AdminAttackSpeedBonusStacks => adminAttackSpeedBonusStacks;

        /// <summary>Admin Tool extra Max HP bonus stacks (<c>+20 HP/stack</c>, <c>0..10</c>).</summary>
        public int AdminMaxHpBonusStacks => adminMaxHpBonusStacks;

        /// <summary>Admin Tool extra Flat Armor bonus stacks (<c>+2 Armor/stack</c>, <c>0..10</c>).</summary>
        public int AdminFlatArmorBonusStacks => adminFlatArmorBonusStacks;

        /// <summary>Admin Tool extra XP Magnet bonus stacks (<c>+25%/stack</c>, <c>0..4</c>).</summary>
        public int AdminMagnetBonusStacks => adminMagnetBonusStacks;

        /// <summary>Current aggregated additive damage bonus from equipped passives (e.g., Ignite Core).</summary>
        public float PassiveDamageBonus => passiveDamageBonus;

        /// <summary>Total additive player damage bonus (<c>PassiveDamageBonus + FallbackDamageBonus</c>).</summary>
        public float PlayerDamageBonus => passiveDamageBonus + fallbackDamageBonus;

        /// <summary>Current aggregated additive attack speed bonus from equipped passives.</summary>
        public float PassiveAttackSpeedBonus => passiveAttackSpeedBonus;

        /// <summary>Current aggregated additive movement speed bonus from equipped passives (Quickstep Boots).</summary>
        public float PassiveMoveSpeedBonus => passiveMoveSpeedBonus;

        /// <summary>Current aggregated additive XP magnet bonus from equipped passives (Soul Magnet).</summary>
        public float PassiveMagnetBonus => passiveMagnetBonus;

        /// <summary>Current aggregated additive MaxHP bonus fraction from equipped passives (Blood Ember).</summary>
        public float PassiveMaxHpBonus => passiveMaxHpBonus;

        /// <summary>Current aggregated flat armor bonus from equipped passives (Blood Ember).</summary>
        public int PassiveFlatArmor => passiveFlatArmor;

        /// <summary>Whether Last-Breath Surge synergy overload is currently active.</summary>
        public bool IsSurgeActive => isSurgeActive;

        /// <summary>Active additive damage bonus from Last-Breath Surge (<c>0.50f</c> when active, <c>0f</c> otherwise).</summary>
        public float SurgeDamageBonus => isSurgeActive ? surgeDamageBonus : 0f;

        /// <summary>Active additive attack speed bonus from Last-Breath Surge (<c>0.50f</c> when active, <c>0f</c> otherwise).</summary>
        public float SurgeAttackSpeedBonus => isSurgeActive ? surgeAttackSpeedBonus : 0f;

        /// <summary>Configured starting weapon identifier (default <c>lantern_bolt</c>).</summary>
        public string StartingWeaponId => startingWeaponId;

        /// <summary>Active read-only weapon catalog list.</summary>
        public IReadOnlyList<WeaponConfigSO> WeaponCatalog
        {
            get
            {
                EnsureInitialized();
                return activeWeaponCatalog;
            }
        }

        /// <summary>Active read-only passive catalog list.</summary>
        public IReadOnlyList<PassiveConfigSO> PassiveCatalog
        {
            get
            {
                EnsureInitialized();
                return activePassiveCatalog;
            }
        }

        /// <summary>Whether Lantern Bolt has finished cooldown and is ready to fire on target acquisition.</summary>
        public bool IsLanternBoltReady => IsWeaponOwned(WeaponConfigSO.LanternBoltId) && boltCooldownTimer <= 0f;

        /// <summary>Number of pooled projectiles currently tracked by this combat manager.</summary>
        public int ActiveTrackedProjectileCount => activeProjectileCount;

        /// <summary>Most recent target selected by Lantern Bolt auto-targeting, if any.</summary>
        public PooledEnemy LastLanternTarget => lastLanternTarget;

        /// <summary>Wired unpooled 4-child Pumpkin Orbit rig, if configured.</summary>
        public PumpkinOrbitRig OrbitRig => pumpkinOrbitRig;

        private void Awake()
        {
            ResolveDependencies();
        }

        private void Start()
        {
            EnsureInitialized();
        }

        private void OnEnable()
        {
            ResolveDependencies();
            SubscribeBusEvents();
            SyncCoordinatorRegistration(shouldRegister: true);
            SyncLifecycleRegistration(shouldRegister: true);
        }

        private void OnDisable()
        {
            UnsubscribeBusEvents();
            SyncCoordinatorRegistration(shouldRegister: false);
            SyncLifecycleRegistration(shouldRegister: false);
        }

        private void OnDestroy()
        {
            UnsubscribeBusEvents();
            SyncCoordinatorRegistration(shouldRegister: false);
            SyncLifecycleRegistration(shouldRegister: false);
            OnLoadoutChanged = null;

            Array.Clear(targetingOverlapBuffer, 0, targetingOverlapBuffer.Length);
            Array.Clear(projectileHitBuffer, 0, projectileHitBuffer.Length);
            Array.Clear(splitSearchBuffer, 0, splitSearchBuffer.Length);
            Array.Clear(pulseHitScratchIds, 0, pulseHitScratchIds.Length);
            Array.Clear(activeProjectiles, 0, activeProjectiles.Length);
            activeProjectileCount = 0;
            lastLanternTarget = null;
            contactFilterInitialized = false;

            DestroyOwnedCatalogAssets();
            if (ownsRuntimeFeatureFlags && featureFlags != null)
            {
                DestroyRuntimeAsset(featureFlags);
                featureFlags = null;
                ownsRuntimeFeatureFlags = false;
            }
        }

        /// <summary>
        /// Programmatically wires combat catalog and service dependencies for runtime bootstrappers
        /// or automated tests without mutating serialized <see cref="ScriptableObject"/> assets.
        /// </summary>
        /// <param name="targetHealthService">Optional <see cref="IHealthDamageService"/> for <see cref="ApplyWeaponDamage(string, PooledEnemy, float, Vector2)"/>.</param>
        /// <param name="targetFeatureFlags">Optional <see cref="RunFeatureFlags"/> gating Vertical Slice weapons.</param>
        /// <param name="targetSurgeController">Optional <see cref="LastBreathSurgeController"/> providing live Surge bonuses.</param>
        /// <param name="targetLifecycleController">Optional <see cref="RunLifecycleController"/> driving <see cref="IRunLifecycleResettable"/>.</param>
        /// <param name="targetWeaponConfigs">Optional custom weapon catalog list; uses default 4-weapon fallback if null/empty.</param>
        /// <param name="targetPassiveConfigs">Optional custom passive catalog list; uses default 4-passive fallback if null/empty.</param>
        /// <param name="targetStartingWeaponId">Optional starting weapon ID override (defaults to <c>lantern_bolt</c>).</param>
        public void Configure(
            IHealthDamageService targetHealthService = null,
            RunFeatureFlags targetFeatureFlags = null,
            LastBreathSurgeController targetSurgeController = null,
            RunLifecycleController targetLifecycleController = null,
            IReadOnlyList<WeaponConfigSO> targetWeaponConfigs = null,
            IReadOnlyList<PassiveConfigSO> targetPassiveConfigs = null,
            string targetStartingWeaponId = null)
        {
            if (targetHealthService != null)
            {
                healthService = targetHealthService;
                if (targetHealthService is MonoBehaviour healthBehaviour)
                {
                    healthServiceBehaviour = healthBehaviour;
                }
            }

            if (targetFeatureFlags != null)
            {
                if (ownsRuntimeFeatureFlags && featureFlags != null && !ReferenceEquals(featureFlags, targetFeatureFlags))
                {
                    DestroyRuntimeAsset(featureFlags);
                }

                featureFlags = targetFeatureFlags;
                ownsRuntimeFeatureFlags = false;
            }

            if (targetSurgeController != null)
            {
                surgeController = targetSurgeController;
            }

            if (targetLifecycleController != null && !ReferenceEquals(runLifecycleController, targetLifecycleController))
            {
                SyncLifecycleRegistration(shouldRegister: false);
                runLifecycleController = targetLifecycleController;
            }

            if (targetStartingWeaponId != null)
            {
                startingWeaponId = targetStartingWeaponId;
            }

            ResolveDependencies();
            RebuildCatalog(targetWeaponConfigs ?? weaponConfigs, targetPassiveConfigs ?? passiveConfigs);
            isInitialized = true;
            ResetRunInternal(force: true);

            if (surgeController != null && surgeController.IsSurgeActive)
            {
                SetSurgeState(
                    true,
                    surgeController.SurgeDamageBonus,
                    surgeController.SurgeAttackSpeedBonus);
            }

            if (isActiveAndEnabled)
            {
                SubscribeBusEvents();
                SyncCoordinatorRegistration(shouldRegister: true);
                SyncLifecycleRegistration(shouldRegister: true);
            }
        }

        /// <summary>
        /// Programmatically wires Story 6-2 runtime combat collaborators (pooling, simulation tick,
        /// run phase gate, movement, XP draft magnet, arena bounds, and unpooled Pumpkin Orbit rig).
        /// </summary>
        public void ConfigureRuntimeCombat(
            ObjectPoolService targetPoolService = null,
            SimulationCoordinator targetSimulationCoordinator = null,
            RunStateManager targetRunStateManager = null,
            PlayerMovement targetPlayerMovement = null,
            Transform targetPlayerTransform = null,
            XpDraftService targetXpDraftService = null,
            ArenaBounds targetArenaBounds = null,
            PumpkinOrbitRig targetOrbitRig = null)
        {
            if (targetPoolService != null)
            {
                poolService = targetPoolService;
            }

            if (targetSimulationCoordinator != null && !ReferenceEquals(simulationCoordinator, targetSimulationCoordinator))
            {
                SyncCoordinatorRegistration(shouldRegister: false);
                simulationCoordinator = targetSimulationCoordinator;
            }

            if (targetRunStateManager != null)
            {
                runStateManager = targetRunStateManager;
            }

            if (targetPlayerMovement != null)
            {
                playerMovement = targetPlayerMovement;
            }

            if (targetPlayerTransform != null)
            {
                playerTransform = targetPlayerTransform;
            }

            if (targetXpDraftService != null)
            {
                xpDraftService = targetXpDraftService;
            }

            if (targetArenaBounds != null)
            {
                arenaBounds = targetArenaBounds;
            }

            if (targetOrbitRig != null)
            {
                pumpkinOrbitRig = targetOrbitRig;
            }

            ResolveDependencies();
            EnsureInitialized();
            EnsureEnemyContactFilterInitialized();
            PropagatePassiveBonuses();
            SyncPumpkinOrbitRig();

            if (isActiveAndEnabled)
            {
                SubscribeBusEvents();
                SyncCoordinatorRegistration(shouldRegister: true);
                SyncLifecycleRegistration(shouldRegister: true);
            }
        }

        /// <inheritdoc />
        public IReadOnlyList<DraftCardDefinition> GetEligibleUpgrades()
        {
            EnsureInitialized();
            eligibleUpgradeBuffer.Clear();

            bool allowVerticalSlice = ResolveFeatureFlags().VerticalSliceWeaponsEnabled;
            int ownedWeapons = weaponLevels.Count;
            int ownedPassives = passiveLevels.Count;

            for (int i = 0; i < activeWeaponCatalog.Count; i++)
            {
                WeaponConfigSO weapon = activeWeaponCatalog[i];
                if (weapon == null)
                {
                    continue;
                }

                if (weapon.IsVerticalSlice && !allowVerticalSlice)
                {
                    continue;
                }

                string id = weapon.WeaponId;
                int currentLevel = GetWeaponLevelInternal(id);
                int maxLevel = Mathf.Min(weapon.MaxLevel, MaxUpgradeLevel);
                if (currentLevel >= maxLevel)
                {
                    continue;
                }

                bool isOwned = currentLevel > 0;
                if (!isOwned && ownedWeapons >= MaxWeaponSlots)
                {
                    continue;
                }

                int nextLevel = currentLevel + 1;
                eligibleUpgradeBuffer.Add(new DraftCardDefinition(
                    id,
                    weapon.DisplayName,
                    weapon.GetDescriptionForLevel(nextLevel),
                    UpgradeSlotCategory.Weapon,
                    DraftCardKind.WeaponUpgrade,
                    currentLevel,
                    nextLevel,
                    maxLevel,
                    isOwned));
            }

            for (int i = 0; i < activePassiveCatalog.Count; i++)
            {
                PassiveConfigSO passive = activePassiveCatalog[i];
                if (passive == null)
                {
                    continue;
                }

                if (passive.IsVerticalSlice && !allowVerticalSlice)
                {
                    continue;
                }

                string id = passive.PassiveId;
                int currentLevel = GetPassiveLevelInternal(id);
                int maxLevel = Mathf.Min(passive.MaxLevel, MaxUpgradeLevel);
                if (currentLevel >= maxLevel)
                {
                    continue;
                }

                bool isOwned = currentLevel > 0;
                if (!isOwned && ownedPassives >= MaxPassiveSlots)
                {
                    continue;
                }

                int nextLevel = currentLevel + 1;
                eligibleUpgradeBuffer.Add(new DraftCardDefinition(
                    id,
                    passive.DisplayName,
                    passive.GetDescriptionForLevel(nextLevel),
                    UpgradeSlotCategory.Passive,
                    DraftCardKind.PassiveUpgrade,
                    currentLevel,
                    nextLevel,
                    maxLevel,
                    isOwned));
            }

            return eligibleUpgradeBuffer;
        }

        /// <inheritdoc />
        public void ApplyUpgradeChoice(string upgradeId)
        {
            EnsureInitialized();
            if (string.IsNullOrEmpty(upgradeId))
            {
                return;
            }

            bool allowVerticalSlice = ResolveFeatureFlags().VerticalSliceWeaponsEnabled;

            if (TryFindWeaponConfig(upgradeId, out WeaponConfigSO weapon))
            {
                if (weapon.IsVerticalSlice && !allowVerticalSlice)
                {
                    return;
                }

                string weaponId = weapon.WeaponId;
                int currentLevel = GetWeaponLevelInternal(weaponId);
                int maxLevel = Mathf.Min(weapon.MaxLevel, MaxUpgradeLevel);
                if (currentLevel >= maxLevel)
                {
                    return;
                }

                if (currentLevel == 0)
                {
                    if (weaponLevels.Count >= MaxWeaponSlots)
                    {
                        return;
                    }

                    weaponLevels[weaponId] = 1;
                    if (!weaponDamageBreakdown.ContainsKey(weaponId))
                    {
                        weaponDamageBreakdown[weaponId] = 0;
                    }
                }
                else
                {
                    weaponLevels[weaponId] = currentLevel + 1;
                }

                SyncPumpkinOrbitRig();
                EmitLoadoutChanged();
                return;
            }

            if (TryFindPassiveConfig(upgradeId, out PassiveConfigSO passive))
            {
                if (passive.IsVerticalSlice && !allowVerticalSlice)
                {
                    return;
                }

                string passiveId = passive.PassiveId;
                int currentLevel = GetPassiveLevelInternal(passiveId);
                int maxLevel = Mathf.Min(passive.MaxLevel, MaxUpgradeLevel);
                if (currentLevel >= maxLevel)
                {
                    return;
                }

                if (currentLevel == 0)
                {
                    if (passiveLevels.Count >= MaxPassiveSlots)
                    {
                        return;
                    }

                    passiveLevels[passiveId] = 1;
                }
                else
                {
                    passiveLevels[passiveId] = currentLevel + 1;
                }

                RecalculatePassiveBonuses();
                SyncPumpkinOrbitRig();
                EmitLoadoutChanged();
            }
        }

        /// <inheritdoc />
        public void ApplyFallbackDamageBonus(float delta)
        {
            EnsureInitialized();
            if (float.IsNaN(delta) || float.IsInfinity(delta) || delta <= 0f)
            {
                return;
            }

            fallbackDamageBonus = Mathf.Clamp(fallbackDamageBonus + delta, 0f, MaxFallbackDamageBonus);
        }

        /// <summary>
        /// Directly sets the level of <paramref name="weaponId"/> (<c>0</c> removes weapon, <c>1..MaxLevel</c> equips/upgrades)
        /// for Admin Tool testing without mutating serialized assets.
        /// </summary>
        public void SetWeaponLevelAdmin(string weaponId, int targetLevel)
        {
            EnsureInitialized();
            if (string.IsNullOrEmpty(weaponId) || !TryFindWeaponConfig(weaponId, out WeaponConfigSO weapon))
            {
                return;
            }

            string canonicalId = weapon.WeaponId;
            int maxLevel = Mathf.Min(weapon.MaxLevel, MaxUpgradeLevel);
            int clamped = Mathf.Clamp(targetLevel, 0, maxLevel);
            int previous = GetWeaponLevelInternal(canonicalId);
            if (clamped == previous)
            {
                return;
            }

            if (clamped <= 0)
            {
                weaponLevels.Remove(canonicalId);
                if (string.Equals(canonicalId, WeaponConfigSO.LanternBoltId, StringComparison.Ordinal))
                {
                    boltCooldownTimer = 0f;
                }
                else if (string.Equals(canonicalId, WeaponConfigSO.ReaperScytheId, StringComparison.Ordinal))
                {
                    scytheCooldownTimer = 0f;
                }
                else if (string.Equals(canonicalId, WeaponConfigSO.EmberNovaId, StringComparison.Ordinal))
                {
                    novaCooldownTimer = 0f;
                    novaSecondWavePending = false;
                    novaSecondWaveTimer = 0f;
                }
            }
            else
            {
                if (previous == 0 && weaponLevels.Count >= MaxWeaponSlots)
                {
                    return;
                }

                weaponLevels[canonicalId] = clamped;
                if (!weaponDamageBreakdown.ContainsKey(canonicalId))
                {
                    weaponDamageBreakdown[canonicalId] = 0;
                }
            }

            SyncPumpkinOrbitRig();
            EmitLoadoutChanged();
        }

        /// <summary>
        /// Directly sets the level of <paramref name="passiveId"/> (<c>0</c> removes passive, <c>1..MaxLevel</c> equips/upgrades)
        /// and immediately recalculates all propagated player bonuses for Admin Tool testing.
        /// </summary>
        public void SetPassiveLevelAdmin(string passiveId, int targetLevel)
        {
            EnsureInitialized();
            if (string.IsNullOrEmpty(passiveId) || !TryFindPassiveConfig(passiveId, out PassiveConfigSO passive))
            {
                return;
            }

            string canonicalId = passive.PassiveId;
            int maxLevel = Mathf.Min(passive.MaxLevel, MaxUpgradeLevel);
            int clamped = Mathf.Clamp(targetLevel, 0, maxLevel);
            int previous = GetPassiveLevelInternal(canonicalId);
            if (clamped == previous)
            {
                return;
            }

            if (clamped <= 0)
            {
                passiveLevels.Remove(canonicalId);
            }
            else
            {
                if (previous == 0 && passiveLevels.Count >= MaxPassiveSlots)
                {
                    return;
                }

                passiveLevels[canonicalId] = clamped;
            }

            RecalculatePassiveBonuses();
            SyncPumpkinOrbitRig();
            EmitLoadoutChanged();
        }

        /// <summary>
        /// Directly sets the number of <c>+8%</c> Run Damage Fallback bonus stacks (<c>0..25</c>) for Admin Tool testing.
        /// </summary>
        public void SetFallbackDamageStacksAdmin(int stacks)
        {
            EnsureInitialized();
            int clamped = Mathf.Clamp(stacks, 0, 25);
            fallbackDamageBonus = Mathf.Clamp(clamped * FallbackDamageStep, 0f, MaxFallbackDamageBonus);
            EmitLoadoutChanged();
        }

        /// <summary>
        /// Directly adjusts Admin Tool extra bonus stat stacks (Move Speed, Attack Speed, Max HP, Flat Armor, XP Magnet)
        /// and immediately propagates updated totals to player movement, health, XP magnet, and orbit rig.
        /// </summary>
        public void SetAdminBonusStatStacks(
            int? moveSpeedStacks = null,
            int? attackSpeedStacks = null,
            int? maxHpStacks = null,
            int? flatArmorStacks = null,
            int? magnetStacks = null)
        {
            EnsureInitialized();
            if (moveSpeedStacks.HasValue)
            {
                adminMoveSpeedBonusStacks = Mathf.Clamp(moveSpeedStacks.Value, 0, 10);
            }

            if (attackSpeedStacks.HasValue)
            {
                adminAttackSpeedBonusStacks = Mathf.Clamp(attackSpeedStacks.Value, 0, 10);
            }

            if (maxHpStacks.HasValue)
            {
                adminMaxHpBonusStacks = Mathf.Clamp(maxHpStacks.Value, 0, 10);
            }

            if (flatArmorStacks.HasValue)
            {
                adminFlatArmorBonusStacks = Mathf.Clamp(flatArmorStacks.Value, 0, 10);
            }

            if (magnetStacks.HasValue)
            {
                adminMagnetBonusStacks = Mathf.Clamp(magnetStacks.Value, 0, 4);
            }

            RecalculatePassiveBonuses();
            SyncPumpkinOrbitRig();
            EmitLoadoutChanged();
        }

        /// <inheritdoc />
        public IReadOnlyDictionary<string, int> GetWeaponDamageBreakdown()
        {
            EnsureInitialized();
            return readOnlyDamageBreakdown;
        }

        /// <summary>
        /// Updates the runtime Surge overload state and bonuses explicitly (also updated automatically
        /// via <see cref="GameEventBus.OnSurgeStateChanged"/>).
        /// </summary>
        /// <param name="active">Whether Surge overload is currently active.</param>
        /// <param name="damageBonus">Additive Surge damage bonus (default <c>0.50f</c> when active).</param>
        /// <param name="attackSpeedBonus">Additive Surge attack speed bonus (default <c>0.50f</c> when active).</param>
        public void SetSurgeState(
            bool active,
            float damageBonus = DefaultSurgeDamageBonus,
            float attackSpeedBonus = DefaultSurgeAttackSpeedBonus)
        {
            EnsureInitialized();
            isSurgeActive = active;
            if (active)
            {
                surgeDamageBonus = SanitizeNonNegative(damageBonus);
                surgeAttackSpeedBonus = SanitizeNonNegative(attackSpeedBonus);
            }
            else
            {
                surgeDamageBonus = 0f;
                surgeAttackSpeedBonus = 0f;
            }

            SyncPumpkinOrbitRig();
        }

        /// <summary>Returns the current upgrade level (<c>0..3</c>) for <paramref name="weaponId"/>.</summary>
        public int GetWeaponLevel(string weaponId)
        {
            EnsureInitialized();
            return GetWeaponLevelInternal(weaponId);
        }

        /// <summary>Returns the current upgrade level (<c>0..3</c>) for <paramref name="passiveId"/>.</summary>
        public int GetPassiveLevel(string passiveId)
        {
            EnsureInitialized();
            return GetPassiveLevelInternal(passiveId);
        }

        /// <summary>Returns <c>true</c> if <paramref name="weaponId"/> is currently equipped (<c>level &gt;= 1</c>).</summary>
        public bool IsWeaponOwned(string weaponId) => GetWeaponLevel(weaponId) > 0;

        /// <summary>Returns <c>true</c> if <paramref name="passiveId"/> is currently equipped (<c>level &gt;= 1</c>).</summary>
        public bool IsPassiveOwned(string passiveId) => GetPassiveLevel(passiveId) > 0;

        /// <summary>Resolves the <see cref="WeaponConfigSO"/> entry for <paramref name="weaponId"/>, or <c>null</c> if absent.</summary>
        public WeaponConfigSO GetWeaponConfig(string weaponId)
        {
            EnsureInitialized();
            return TryFindWeaponConfig(weaponId, out WeaponConfigSO config) ? config : null;
        }

        /// <summary>Resolves the <see cref="PassiveConfigSO"/> entry for <paramref name="passiveId"/>, or <c>null</c> if absent.</summary>
        public PassiveConfigSO GetPassiveConfig(string passiveId)
        {
            EnsureInitialized();
            return TryFindPassiveConfig(passiveId, out PassiveConfigSO config) ? config : null;
        }

        /// <summary>
        /// Evaluates <c>effective_fire_interval</c> for <paramref name="weaponId"/> using its equipped level
        /// (falling back to Lv1 when unowned), active Ignite Core attack speed bonus, and active Surge bonus.
        /// Clamps strictly to <c>&gt;= 0.18s</c> with denominator <c>&gt;= 1.0</c>.
        /// </summary>
        public float GetEffectiveFireInterval(string weaponId)
        {
            EnsureInitialized();
            if (!TryFindWeaponConfig(weaponId, out WeaponConfigSO weapon))
            {
                return WeaponConfigSO.MinFireInterval;
            }

            int level = Mathf.Max(1, GetWeaponLevelInternal(weapon.WeaponId));
            return weapon.ComputeEffectiveFireInterval(
                level,
                passiveAttackSpeedBonus,
                SurgeAttackSpeedBonus);
        }

        /// <summary>
        /// Evaluates Pumpkin Orbit per-enemy hit cooldown (<c>&gt;= 0.20s</c>) using active attack speed bonuses.
        /// </summary>
        public float GetEffectiveOrbitHitCooldown(string weaponId = WeaponConfigSO.PumpkinOrbitId)
        {
            EnsureInitialized();
            float baseHitCd = TryFindWeaponConfig(weaponId, out WeaponConfigSO weapon)
                ? weapon.BaseCooldown
                : WeaponConfigSO.DefaultOrbitBaseHitCooldown;
            return WeaponConfigSO.ComputeEffectiveOrbitHitCooldown(
                baseHitCd,
                passiveAttackSpeedBonus,
                SurgeAttackSpeedBonus);
        }

        /// <summary>
        /// Evaluates <c>weapon_base_damage</c> for <paramref name="weaponId"/> at its currently equipped level
        /// (<c>0f</c> if unowned or unknown).
        /// </summary>
        public float GetWeaponBaseDamage(string weaponId)
        {
            EnsureInitialized();
            if (!TryFindWeaponConfig(weaponId, out WeaponConfigSO weapon))
            {
                return 0f;
            }

            int level = GetWeaponLevelInternal(weapon.WeaponId);
            return weapon.ComputeWeaponBaseDamage(level);
        }

        /// <summary>
        /// Evaluates <c>synergy_empowered</c> for <paramref name="weaponId"/>:
        /// <c>true</c> permanently at <c>Lv3</c> (<c>MaxUpgradeLevel</c>) or temporarily at <c>Lv2+</c> during Surge.
        /// </summary>
        public bool IsSynergyEmpowered(string weaponId)
        {
            EnsureInitialized();
            if (!TryFindWeaponConfig(weaponId, out WeaponConfigSO weapon))
            {
                return false;
            }

            int level = GetWeaponLevelInternal(weapon.WeaponId);
            return weapon.IsSynergyEmpowered(level, isSurgeActive);
        }

        /// <summary>
        /// Applies weapon damage to <paramref name="target"/> via <see cref="IHealthDamageService.ApplyEnemyDamage(PooledEnemy, float, float, float, float, Vector2)"/>
        /// using current weapon base damage, passive/fallback damage bonuses, and Surge damage bonus, then
        /// records <see cref="DamageResult.ActualDamage"/> into <see cref="GetWeaponDamageBreakdown"/>.
        /// </summary>
        public DamageResult ApplyWeaponDamage(
            string weaponId,
            PooledEnemy target,
            float critMultiplier = 1f,
            Vector2 knockbackImpulse = default)
        {
            EnsureInitialized();
            if (!HasAliveHealthService() || target == null)
            {
                return DamageResult.Zero;
            }

            float baseDamage = GetWeaponBaseDamage(weaponId);
            if (baseDamage <= 0f)
            {
                return DamageResult.Zero;
            }

            DamageResult result = healthService.ApplyEnemyDamage(
                target,
                baseDamage,
                PlayerDamageBonus,
                SurgeDamageBonus,
                critMultiplier,
                knockbackImpulse);

            RecordWeaponDamage(weaponId, result);
            return result;
        }

        /// <summary>
        /// Applies weapon damage to <paramref name="targetId"/> via <see cref="IHealthDamageService.ApplyEnemyDamage(EntityId, float, float, float, float, Vector2)"/>
        /// and records <see cref="DamageResult.ActualDamage"/> into <see cref="GetWeaponDamageBreakdown"/>.
        /// </summary>
        public DamageResult ApplyWeaponDamage(
            string weaponId,
            EntityId targetId,
            float critMultiplier = 1f,
            Vector2 knockbackImpulse = default)
        {
            EnsureInitialized();
            if (!HasAliveHealthService() || targetId == EntityId.None)
            {
                return DamageResult.Zero;
            }

            float baseDamage = GetWeaponBaseDamage(weaponId);
            if (baseDamage <= 0f)
            {
                return DamageResult.Zero;
            }

            DamageResult result = healthService.ApplyEnemyDamage(
                targetId,
                baseDamage,
                PlayerDamageBonus,
                SurgeDamageBonus,
                critMultiplier,
                knockbackImpulse);

            RecordWeaponDamage(weaponId, result);
            return result;
        }

        /// <summary>
        /// Records <see cref="DamageResult.ActualDamage"/> for <paramref name="weaponId"/> into the pre-allocated
        /// End-Run breakdown ledger with zero heap allocations when the weapon key is already registered.
        /// </summary>
        public void RecordWeaponDamage(string weaponId, DamageResult damageResult)
        {
            RecordWeaponDamage(weaponId, damageResult.ActualDamage);
        }

        /// <summary>
        /// Records <paramref name="actualDamage"/> (&gt; 0) for <paramref name="weaponId"/> into the pre-allocated
        /// End-Run breakdown ledger.
        /// </summary>
        public void RecordWeaponDamage(string weaponId, int actualDamage)
        {
            EnsureInitialized();
            if (string.IsNullOrEmpty(weaponId) || actualDamage <= 0)
            {
                return;
            }

            if (weaponDamageBreakdown.TryGetValue(weaponId, out int currentTotal))
            {
                weaponDamageBreakdown[weaponId] = currentTotal + actualDamage;
            }
            else
            {
                weaponDamageBreakdown[weaponId] = actualDamage;
            }
        }

        /// <inheritdoc />
        public void TickCombat(float dt)
        {
            if (Time.timeScale <= 0f || (runStateManager != null && !runStateManager.IsPlaying))
            {
                return;
            }

            float clampedDt = SimulationCoordinator.ClampDeltaTime(dt);
            if (clampedDt <= 0f)
            {
                return;
            }

            EnsureInitialized();
            EnsureEnemyContactFilterInitialized();

            Vector2 playerPos = ResolvePlayerPosition();

            TickLanternBolt(clampedDt, playerPos);
            TickReaperScythe(clampedDt, playerPos);
            TickEmberNova(clampedDt, playerPos);

            if (pumpkinOrbitRig != null)
            {
                pumpkinOrbitRig.TickOrbit(clampedDt, playerPos, this, enemyContactFilter);
            }

            TickActiveProjectiles(clampedDt, playerPos);
        }

        /// <summary>
        /// Runs the smart auto-targeting scan around <paramref name="origin"/> within <paramref name="targetingRange"/>
        /// (<c>10.0u</c> default), prioritizing Elite/Boss enemies within <paramref name="elitePriorityRange"/>
        /// (<c>5.0u</c> default) broken by lowest remaining HP%, otherwise picking the nearest active enemy.
        /// </summary>
        public bool TryAcquireLanternTarget(
            Vector2 origin,
            float targetingRange,
            float elitePriorityRange,
            out PooledEnemy target)
        {
            EnsureEnemyContactFilterInitialized();

            float safeRange = Mathf.Max(0f, targetingRange);
            float safeEliteRange = Mathf.Max(0f, elitePriorityRange);
            float rangeLimitSqr = (safeRange + RangeCheckEpsilon) * (safeRange + RangeCheckEpsilon);
            float eliteLimitSqr = (safeEliteRange + RangeCheckEpsilon) * (safeEliteRange + RangeCheckEpsilon);

            int hitCount = Physics2D.OverlapCircle(origin, safeRange, enemyContactFilter, targetingOverlapBuffer);
            int clampedCount = hitCount < targetingOverlapBuffer.Length ? hitCount : targetingOverlapBuffer.Length;

            PooledEnemy bestPriorityTarget = null;
            float bestPriorityHpRatio = float.MaxValue;
            float bestPriorityDistSqr = float.MaxValue;

            PooledEnemy bestNearestTarget = null;
            float bestNearestDistSqr = float.MaxValue;
            float bestNearestHpRatio = float.MaxValue;

            for (int i = 0; i < clampedCount; i++)
            {
                Collider2D col = targetingOverlapBuffer[i];
                if (!TryResolveValidEnemy(col, out PooledEnemy enemy))
                {
                    continue;
                }

                Vector3 enemyPos3 = enemy.transform.position;
                float dx = enemyPos3.x - origin.x;
                float dy = enemyPos3.y - origin.y;
                float distSqr = dx * dx + dy * dy;
                if (distSqr > rangeLimitSqr)
                {
                    continue;
                }

                float hpRatio = enemy.MaxHp > 0f ? Mathf.Clamp01(enemy.CurrentHp / enemy.MaxHp) : 1f;
                bool isEliteOrBoss = enemy.EnemyType == EnemyType.ElitePumpkinLord || enemy.EnemyType == EnemyType.LordOfShadows;

                if (isEliteOrBoss && distSqr <= eliteLimitSqr)
                {
                    if (bestPriorityTarget == null ||
                        hpRatio < bestPriorityHpRatio - 1e-5f ||
                        (Mathf.Abs(hpRatio - bestPriorityHpRatio) <= 1e-5f && distSqr < bestPriorityDistSqr))
                    {
                        bestPriorityTarget = enemy;
                        bestPriorityHpRatio = hpRatio;
                        bestPriorityDistSqr = distSqr;
                    }
                }
                else if (bestPriorityTarget == null)
                {
                    if (bestNearestTarget == null ||
                        distSqr < bestNearestDistSqr - 1e-5f ||
                        (Mathf.Abs(distSqr - bestNearestDistSqr) <= 1e-5f && hpRatio < bestNearestHpRatio))
                    {
                        bestNearestTarget = enemy;
                        bestNearestDistSqr = distSqr;
                        bestNearestHpRatio = hpRatio;
                    }
                }
            }

            target = bestPriorityTarget != null ? bestPriorityTarget : bestNearestTarget;
            lastLanternTarget = target;
            return target != null;
        }

        /// <inheritdoc />
        public void OnRunReset()
        {
            ResetRun();
        }

        /// <summary>
        /// Resets <see cref="FallbackDamageBonus"/>, Surge modifiers, passive modifiers, weapon/passive slots,
        /// and the End-Run damage breakdown ledger, then re-equips the starting weapon at Lv1.
        /// </summary>
        public void ResetRun()
        {
            ResetRunInternal(force: false);
        }

        private void ResetRunInternal(bool force)
        {
            EnsureCatalogInitialized();
            if (!force && IsAtBaselineResetState())
            {
                return;
            }

            ReleaseAllTrackedProjectiles();
            if (poolService != null && poolService.IsInitialized)
            {
                poolService.ReleaseAll(PoolCategory.Projectile);
            }

            if (pumpkinOrbitRig != null)
            {
                pumpkinOrbitRig.ResetRig();
            }

            boltCooldownTimer = 0f;
            scytheCooldownTimer = 0f;
            novaCooldownTimer = 0f;
            novaSecondWavePending = false;
            novaSecondWaveTimer = 0f;
            lastLanternTarget = null;
            if (pendingSplitCount > 0)
            {
                Array.Clear(pendingSplitSpawns, 0, pendingSplitCount);
                pendingSplitCount = 0;
            }

            fallbackDamageBonus = 0f;
            adminMoveSpeedBonusStacks = 0;
            adminAttackSpeedBonusStacks = 0;
            adminMaxHpBonusStacks = 0;
            adminFlatArmorBonusStacks = 0;
            adminMagnetBonusStacks = 0;
            isSurgeActive = false;
            surgeDamageBonus = 0f;
            surgeAttackSpeedBonus = 0f;

            weaponLevels.Clear();
            passiveLevels.Clear();
            weaponDamageBreakdown.Clear();

            EquipStartingWeaponIfConfigured();
            RecalculatePassiveBonuses();
            SyncPumpkinOrbitRig();
            EmitLoadoutChanged();
        }

        private bool IsAtBaselineResetState()
        {
            if (fallbackDamageBonus != 0f ||
                adminMoveSpeedBonusStacks != 0 ||
                adminAttackSpeedBonusStacks != 0 ||
                adminMaxHpBonusStacks != 0 ||
                adminFlatArmorBonusStacks != 0 ||
                adminMagnetBonusStacks != 0 ||
                isSurgeActive ||
                passiveLevels.Count > 0 ||
                activeProjectileCount > 0 ||
                pendingSplitCount > 0 ||
                lastLanternTarget != null ||
                novaSecondWavePending ||
                boltCooldownTimer != 0f ||
                scytheCooldownTimer != 0f ||
                novaCooldownTimer != 0f)
            {
                return false;
            }

            if (poolService != null && poolService.IsInitialized && poolService.ActiveProjectileCount > 0)
            {
                return false;
            }

            if (pumpkinOrbitRig != null && pumpkinOrbitRig.ActiveOrbCount > 0)
            {
                return false;
            }

            if (string.IsNullOrEmpty(startingWeaponId) || !TryFindWeaponConfig(startingWeaponId, out WeaponConfigSO starter) ||
                (starter.IsVerticalSlice && !ResolveFeatureFlags().VerticalSliceWeaponsEnabled))
            {
                return weaponLevels.Count == 0 && weaponDamageBreakdown.Count == 0;
            }

            string starterId = starter.WeaponId;
            return weaponLevels.Count == 1
                && weaponLevels.TryGetValue(starterId, out int starterLevel)
                && starterLevel == 1
                && weaponDamageBreakdown.Count == 1
                && weaponDamageBreakdown.TryGetValue(starterId, out int starterDamage)
                && starterDamage == 0;
        }

        private void EnsureInitialized()
        {
            if (!isInitialized)
            {
                ResolveDependencies();
                EnsureCatalogInitialized();
                isInitialized = true;
                ResetRunInternal(force: true);
            }

            if (!isSubscribed && isActiveAndEnabled)
            {
                SubscribeBusEvents();
            }
        }

        private void EnsureCatalogInitialized()
        {
            if (activeWeaponCatalog.Count > 0 || activePassiveCatalog.Count > 0)
            {
                return;
            }

            RebuildCatalog(weaponConfigs, passiveConfigs);
        }

        private void RebuildCatalog(
            IReadOnlyList<WeaponConfigSO> customWeapons,
            IReadOnlyList<PassiveConfigSO> customPassives)
        {
            DestroyOwnedCatalogAssets();
            activeWeaponCatalog.Clear();
            activePassiveCatalog.Clear();

            if (customWeapons != null && customWeapons.Count > 0)
            {
                for (int i = 0; i < customWeapons.Count; i++)
                {
                    if (customWeapons[i] != null)
                    {
                        activeWeaponCatalog.Add(customWeapons[i]);
                    }
                }
            }

            if (activeWeaponCatalog.Count == 0)
            {
                AddRuntimeWeaponFallback(WeaponConfigSO.CreateLanternBoltFallback());
                AddRuntimeWeaponFallback(WeaponConfigSO.CreatePumpkinOrbitFallback());
                AddRuntimeWeaponFallback(WeaponConfigSO.CreateReaperScytheFallback());
                AddRuntimeWeaponFallback(WeaponConfigSO.CreateEmberNovaFallback());
            }

            if (customPassives != null && customPassives.Count > 0)
            {
                for (int i = 0; i < customPassives.Count; i++)
                {
                    if (customPassives[i] != null)
                    {
                        activePassiveCatalog.Add(customPassives[i]);
                    }
                }
            }

            if (activePassiveCatalog.Count == 0)
            {
                AddRuntimePassiveFallback(PassiveConfigSO.CreateQuickstepBootsFallback());
                AddRuntimePassiveFallback(PassiveConfigSO.CreateSoulMagnetFallback());
                AddRuntimePassiveFallback(PassiveConfigSO.CreateIgniteCoreFallback());
                AddRuntimePassiveFallback(PassiveConfigSO.CreateBloodEmberFallback());
            }
        }

        private void AddRuntimeWeaponFallback(WeaponConfigSO config)
        {
            activeWeaponCatalog.Add(config);
            ownedRuntimeWeapons.Add(config);
        }

        private void AddRuntimePassiveFallback(PassiveConfigSO config)
        {
            activePassiveCatalog.Add(config);
            ownedRuntimePassives.Add(config);
        }

        private void EquipStartingWeaponIfConfigured()
        {
            if (string.IsNullOrEmpty(startingWeaponId))
            {
                return;
            }

            if (TryFindWeaponConfig(startingWeaponId, out WeaponConfigSO starter))
            {
                bool allowVerticalSlice = ResolveFeatureFlags().VerticalSliceWeaponsEnabled;
                if (!starter.IsVerticalSlice || allowVerticalSlice)
                {
                    string id = starter.WeaponId;
                    weaponLevels[id] = 1;
                    weaponDamageBreakdown[id] = 0;
                }
            }
        }

        private void RecalculatePassiveBonuses()
        {
            float dmg = 0f;
            float atkSpd = 0f;
            float moveSpd = 0f;
            float magnet = 0f;
            float maxHp = 0f;
            int armor = 0;

            for (int i = 0; i < activePassiveCatalog.Count; i++)
            {
                PassiveConfigSO passive = activePassiveCatalog[i];
                if (passive == null)
                {
                    continue;
                }

                int level = GetPassiveLevelInternal(passive.PassiveId);
                if (level <= 0)
                {
                    continue;
                }

                dmg += passive.GetDamageBonus(level);
                atkSpd += passive.GetAttackSpeedBonus(level);
                moveSpd += passive.GetMoveSpeedBonus(level);
                magnet += passive.GetMagnetBonus(level);
                maxHp += passive.GetMaxHpBonus(level);
                armor += passive.GetFlatArmor(level);
            }

            passiveDamageBonus = dmg;
            passiveAttackSpeedBonus = atkSpd + (adminAttackSpeedBonusStacks * 0.10f);
            passiveMoveSpeedBonus = moveSpd + (adminMoveSpeedBonusStacks * 0.10f);
            passiveMagnetBonus = Mathf.Clamp01(magnet + (adminMagnetBonusStacks * 0.25f));
            passiveMaxHpBonus = maxHp;
            passiveFlatArmor = Mathf.Clamp(armor + (adminFlatArmorBonusStacks * 2), 0, HealthDamageService.MaxFlatArmor);

            PropagatePassiveBonuses();
        }

        private void PropagatePassiveBonuses()
        {
            if (playerMovement != null)
            {
                playerMovement.SetPassiveSpeedBonus(passiveMoveSpeedBonus);
            }

            if (xpDraftService != null)
            {
                xpDraftService.SetPassiveMagnetBonus(passiveMagnetBonus);
            }

            if (HasAliveHealthService())
            {
                int baseHp = healthService is HealthDamageService concreteHealth
                    ? concreteHealth.BasePlayerHp
                    : HealthDamageService.DefaultBasePlayerHp;
                healthService.RecalculateMaxHp(baseHp, passiveMaxHpBonus, adminMaxHpBonusStacks * 20);
                healthService.SetFlatArmor(passiveFlatArmor);
            }
        }

        private int GetWeaponLevelInternal(string weaponId)
        {
            if (string.IsNullOrEmpty(weaponId))
            {
                return 0;
            }

            return weaponLevels.TryGetValue(weaponId, out int level) ? level : 0;
        }

        private int GetPassiveLevelInternal(string passiveId)
        {
            if (string.IsNullOrEmpty(passiveId))
            {
                return 0;
            }

            return passiveLevels.TryGetValue(passiveId, out int level) ? level : 0;
        }

        private bool TryFindWeaponConfig(string weaponId, out WeaponConfigSO matched)
        {
            if (!string.IsNullOrEmpty(weaponId))
            {
                for (int i = 0; i < activeWeaponCatalog.Count; i++)
                {
                    WeaponConfigSO candidate = activeWeaponCatalog[i];
                    if (candidate != null && string.Equals(candidate.WeaponId, weaponId, StringComparison.Ordinal))
                    {
                        matched = candidate;
                        return true;
                    }
                }
            }

            matched = null;
            return false;
        }

        private bool TryFindPassiveConfig(string passiveId, out PassiveConfigSO matched)
        {
            if (!string.IsNullOrEmpty(passiveId))
            {
                for (int i = 0; i < activePassiveCatalog.Count; i++)
                {
                    PassiveConfigSO candidate = activePassiveCatalog[i];
                    if (candidate != null && string.Equals(candidate.PassiveId, passiveId, StringComparison.Ordinal))
                    {
                        matched = candidate;
                        return true;
                    }
                }
            }

            matched = null;
            return false;
        }

        private void HandleSurgeStateChanged(SurgeStateChangedEvent evt)
        {
            bool wasSurgeActive = isSurgeActive;
            bool active = evt.CurrentState == SurgeState.Active;
            if (!active)
            {
                SetSurgeState(false, 0f, 0f);
                return;
            }

            float dmgBonus = DefaultSurgeDamageBonus;
            float asBonus = DefaultSurgeAttackSpeedBonus;
            if (surgeController != null && surgeController.IsSurgeActive)
            {
                dmgBonus = surgeController.SurgeDamageBonus;
                asBonus = surgeController.SurgeAttackSpeedBonus;
            }

            SetSurgeState(true, dmgBonus, asBonus);

            if (!wasSurgeActive)
            {
                TryTriggerEmberNovaSurgeBurst();
            }
        }

        private void HandleRunResetEvent()
        {
            ResetRun();
        }

        private void ResolveDependencies()
        {
            if (!HasAliveHealthService())
            {
                healthService = null;
                if (healthServiceBehaviour != null && healthServiceBehaviour is IHealthDamageService resolvedHealth)
                {
                    healthService = resolvedHealth;
                }
                else
                {
                    TryGetComponent(out healthService);
                }
            }

            if (surgeController == null)
            {
                TryGetComponent(out surgeController);
            }

            if (playerMovement == null)
            {
                TryGetComponent(out playerMovement);
            }

            if (playerTransform == null && playerMovement != null)
            {
                playerTransform = playerMovement.transform;
            }

            if (pumpkinOrbitRig == null)
            {
                pumpkinOrbitRig = GetComponentInChildren<PumpkinOrbitRig>(true);
            }
        }

        private bool HasAliveHealthService()
        {
            return healthService != null && (!(healthService is Object healthUnityObj) || healthUnityObj != null);
        }

        private RunFeatureFlags ResolveFeatureFlags()
        {
            if (featureFlags == null)
            {
                featureFlags = RunFeatureFlags.CreateRuntimeInstance();
                ownsRuntimeFeatureFlags = true;
            }

            return featureFlags;
        }

        private void SubscribeBusEvents()
        {
            if (isSubscribed)
            {
                return;
            }

            GameEventBus.OnSurgeStateChanged -= HandleSurgeStateChanged;
            GameEventBus.OnSurgeStateChanged += HandleSurgeStateChanged;

            GameEventBus.OnRunReset -= HandleRunResetEvent;
            GameEventBus.OnRunReset += HandleRunResetEvent;

            isSubscribed = true;
        }

        private void UnsubscribeBusEvents()
        {
            if (!isSubscribed)
            {
                return;
            }

            GameEventBus.OnSurgeStateChanged -= HandleSurgeStateChanged;
            GameEventBus.OnRunReset -= HandleRunResetEvent;

            isSubscribed = false;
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

        private void SyncCoordinatorRegistration(bool shouldRegister)
        {
            if (registeredCoordinator != null &&
                (!shouldRegister || !ReferenceEquals(registeredCoordinator, simulationCoordinator)))
            {
                registeredCoordinator.UnregisterCombat(this);
                registeredCoordinator = null;
            }

            if (shouldRegister && simulationCoordinator != null && registeredCoordinator == null)
            {
                simulationCoordinator.RegisterCombat(this);
                registeredCoordinator = simulationCoordinator;
            }
        }

        private void EmitLoadoutChanged()
        {
            OnLoadoutChanged?.Invoke();
            GameEventBus.RaiseLoadoutChanged();
        }

        private void SyncPumpkinOrbitRig()
        {
            if (pumpkinOrbitRig == null)
            {
                return;
            }

            int orbitLevel = GetWeaponLevelInternal(WeaponConfigSO.PumpkinOrbitId);
            if (orbitLevel <= 0)
            {
                pumpkinOrbitRig.ResetRig();
                return;
            }

            WeaponConfigSO orbitConfig = TryFindWeaponConfig(WeaponConfigSO.PumpkinOrbitId, out WeaponConfigSO resolved)
                ? resolved
                : null;
            float baseRadius = orbitConfig != null ? orbitConfig.OrbitRadius : WeaponConfigSO.DefaultOrbitRadius;
            float empoweredRadius = orbitConfig != null ? orbitConfig.EmpoweredOrbitRadius : WeaponConfigSO.DefaultEmpoweredOrbitRadius;
            float baseHitCd = orbitConfig != null ? orbitConfig.BaseCooldown : WeaponConfigSO.DefaultOrbitBaseHitCooldown;
            bool empowered = orbitConfig != null
                ? orbitConfig.IsSynergyEmpowered(orbitLevel, isSurgeActive)
                : WeaponConfigSO.EvaluateSynergyEmpowered(orbitLevel, isSurgeActive);

            pumpkinOrbitRig.SyncConfiguration(
                orbitLevel,
                empowered,
                baseRadius,
                empoweredRadius,
                baseHitCd,
                passiveAttackSpeedBonus,
                SurgeAttackSpeedBonus);
            pumpkinOrbitRig.SyncWeaponPresentation(orbitConfig, empowered);
        }

        private void TickLanternBolt(float dt, Vector2 playerPos)
        {
            int level = GetWeaponLevelInternal(WeaponConfigSO.LanternBoltId);
            if (level <= 0)
            {
                boltCooldownTimer = 0f;
                return;
            }

            if (boltCooldownTimer > 0f)
            {
                boltCooldownTimer = Mathf.Max(0f, boltCooldownTimer - dt);
            }

            if (boltCooldownTimer > 0f)
            {
                return;
            }

            if (!TryFindWeaponConfig(WeaponConfigSO.LanternBoltId, out WeaponConfigSO boltConfig))
            {
                return;
            }

            if (!TryAcquireLanternTarget(playerPos, boltConfig.TargetingRange, boltConfig.ElitePriorityRange, out PooledEnemy target))
            {
                // Hold Ready without firing blank shots when 0 enemies occupy targeting range.
                boltCooldownTimer = 0f;
                return;
            }

            if (poolService == null || !poolService.IsInitialized)
            {
                return;
            }

            Vector3 targetPos3 = target.transform.position;
            Vector2 aimDelta = new Vector2(targetPos3.x - playerPos.x, targetPos3.y - playerPos.y);
            Vector2 baseDir = aimDelta.sqrMagnitude > 1e-8f ? aimDelta.normalized : ResolveFacingDirection();

            int shotCount = level == 1 ? 1 : (level == 2 ? 2 : 3);
            int maxHits = level >= 3 ? 2 : 1; // Lv3 pierces 1 target (hits 2 total)
            bool empowered = boltConfig.IsSynergyEmpowered(level, isSurgeActive);

            for (int i = 0; i < shotCount; i++)
            {
                float angleOffsetDeg = 0f;
                if (shotCount == 2)
                {
                    angleOffsetDeg = i == 0 ? -LanternBoltLv2SpreadDeg : LanternBoltLv2SpreadDeg;
                }
                else if (shotCount == 3)
                {
                    angleOffsetDeg = (i - 1) * LanternBoltLv3SpreadDeg;
                }

                Vector2 shotDir = RotateDirection(baseDir, angleOffsetDeg);
                if (TryAcquireTrackedProjectile(playerPos, out PooledProjectile projectile))
                {
                    projectile.ConfigureLinear(
                        WeaponConfigSO.LanternBoltId,
                        shotDir,
                        LanternBoltSpeed,
                        LanternBoltMaxRange,
                        LanternBoltHitRadius,
                        maxHits,
                        knockback: 0f,
                        allowSplitOnFirstHit: empowered,
                        splitChild: false,
                        synergyEmpowered: empowered,
                        visualScale: 1f);
                    projectile.ApplyPresentation(
                        WeaponConfigSO.CreatePresentation(boltConfig, empowered),
                        empowered);
                }
            }

            boltCooldownTimer = boltConfig.ComputeEffectiveFireInterval(
                level,
                passiveAttackSpeedBonus,
                SurgeAttackSpeedBonus);
            GameEventBus.RaiseWeaponFired(new WeaponFiredEvent(WeaponConfigSO.LanternBoltId, empowered));
        }

        private void TickReaperScythe(float dt, Vector2 playerPos)
        {
            int level = GetWeaponLevelInternal(WeaponConfigSO.ReaperScytheId);
            if (level <= 0)
            {
                scytheCooldownTimer = 0f;
                return;
            }

            if (scytheCooldownTimer > 0f)
            {
                scytheCooldownTimer = Mathf.Max(0f, scytheCooldownTimer - dt);
            }

            if (scytheCooldownTimer > 0f)
            {
                return;
            }

            if (poolService == null || !poolService.IsInitialized ||
                !TryFindWeaponConfig(WeaponConfigSO.ReaperScytheId, out WeaponConfigSO scytheConfig))
            {
                return;
            }

            Vector2 facingDir = ResolveFacingDirection();
            float scaleMult = level >= 2 ? ReaperScytheLv2ScaleMultiplier : 1f;
            float range = ReaperScytheBaseRange * scaleMult;
            float hitRadius = ReaperScytheBaseHitRadius * scaleMult;
            float knockback = scytheConfig.KnockbackDistance > 0f ? scytheConfig.KnockbackDistance : 0.25f;
            bool empowered = scytheConfig.IsSynergyEmpowered(level, isSurgeActive);

            if (TryAcquireTrackedProjectile(playerPos, out PooledProjectile projectile))
            {
                if (empowered)
                {
                    projectile.ConfigureBoomerang(
                        WeaponConfigSO.ReaperScytheId,
                        facingDir,
                        ReaperScytheOutboundSpeed,
                        ReaperScytheReturnSpeed,
                        range,
                        hitRadius,
                        knockback,
                        synergyEmpowered: true,
                        visualScale: scaleMult);
                }
                else
                {
                    projectile.ConfigureLinear(
                        WeaponConfigSO.ReaperScytheId,
                        facingDir,
                        ReaperScytheOutboundSpeed,
                        range,
                        hitRadius,
                        maxHitCount: int.MaxValue,
                        knockback: knockback,
                        allowSplitOnFirstHit: false,
                        splitChild: false,
                        synergyEmpowered: false,
                        visualScale: scaleMult);
                }

                projectile.ApplyPresentation(
                    WeaponConfigSO.CreatePresentation(scytheConfig, empowered),
                    empowered);
            }

            scytheCooldownTimer = scytheConfig.ComputeEffectiveFireInterval(
                level,
                passiveAttackSpeedBonus,
                SurgeAttackSpeedBonus);
            GameEventBus.RaiseWeaponFired(new WeaponFiredEvent(WeaponConfigSO.ReaperScytheId, empowered));
        }

        private void TickEmberNova(float dt, Vector2 playerPos)
        {
            int level = GetWeaponLevelInternal(WeaponConfigSO.EmberNovaId);
            if (level <= 0)
            {
                novaCooldownTimer = 0f;
                novaSecondWavePending = false;
                novaSecondWaveTimer = 0f;
                return;
            }

            if (!TryFindWeaponConfig(WeaponConfigSO.EmberNovaId, out WeaponConfigSO novaConfig))
            {
                return;
            }

            if (novaSecondWavePending)
            {
                novaSecondWaveTimer -= dt;
                if (novaSecondWaveTimer <= 0f)
                {
                    novaSecondWavePending = false;
                    novaSecondWaveTimer = 0f;
                    CastEmberNovaPulse(novaConfig, level, playerPos);
                }
            }

            if (novaCooldownTimer > 0f)
            {
                novaCooldownTimer = Mathf.Max(0f, novaCooldownTimer - dt);
            }

            if (novaCooldownTimer > 0f)
            {
                return;
            }

            CastEmberNovaPulse(novaConfig, level, playerPos);

            if (level >= 3)
            {
                novaSecondWavePending = true;
                novaSecondWaveTimer = EmberNovaDoubleWaveDelay;
            }

            novaCooldownTimer = novaConfig.ComputeEffectiveFireInterval(
                level,
                passiveAttackSpeedBonus,
                SurgeAttackSpeedBonus);
        }

        private void TryTriggerEmberNovaSurgeBurst()
        {
            if (Time.timeScale <= 0f || (runStateManager != null && !runStateManager.IsPlaying))
            {
                return;
            }

            int level = GetWeaponLevelInternal(WeaponConfigSO.EmberNovaId);
            if (level < 2)
            {
                return;
            }

            if (!TryFindWeaponConfig(WeaponConfigSO.EmberNovaId, out WeaponConfigSO novaConfig))
            {
                return;
            }

            EnsureEnemyContactFilterInitialized();
            CastEmberNovaPulse(novaConfig, level, ResolvePlayerPosition());
        }

        private void CastEmberNovaPulse(WeaponConfigSO novaConfig, int level, Vector2 center)
        {
            float radius = level >= 2 ? EmberNovaLv2Radius : EmberNovaLv1Radius;
            float knockback = novaConfig.KnockbackDistance > 0f ? novaConfig.KnockbackDistance : EmberNovaDefaultKnockback;
            bool empowered = novaConfig.IsSynergyEmpowered(level, isSurgeActive);
            GameEventBus.RaiseWeaponFired(new WeaponFiredEvent(WeaponConfigSO.EmberNovaId, empowered));

            PooledProjectile pulseProjectile = null;
            if (poolService != null && poolService.IsInitialized &&
                TryAcquireTrackedProjectile(center, out PooledProjectile acquired))
            {
                pulseProjectile = acquired;
                pulseProjectile.ConfigureRadialPulse(
                    WeaponConfigSO.EmberNovaId,
                    radius,
                    knockback,
                    empowered,
                    EmberNovaPulseLifetime);
                pulseProjectile.ApplyPresentation(
                    WeaponConfigSO.CreatePresentation(novaConfig, empowered),
                    empowered);
            }

            int hitCount = Physics2D.OverlapCircle(center, radius, enemyContactFilter, projectileHitBuffer);
            int clampedCount = hitCount < projectileHitBuffer.Length ? hitCount : projectileHitBuffer.Length;
            int scratchHitCount = 0;

            for (int i = 0; i < clampedCount; i++)
            {
                Collider2D col = projectileHitBuffer[i];
                if (!TryResolveValidEnemy(col, out PooledEnemy enemy))
                {
                    continue;
                }

                EntityId enemyId = enemy.gameObject.GetEntityId();
                if (pulseProjectile != null)
                {
                    if (pulseProjectile.HasHitEntity(enemyId))
                    {
                        continue;
                    }

                    pulseProjectile.RegisterHitEntity(enemyId);
                }
                else
                {
                    bool duplicate = false;
                    for (int k = 0; k < scratchHitCount; k++)
                    {
                        if (pulseHitScratchIds[k] == enemyId)
                        {
                            duplicate = true;
                            break;
                        }
                    }

                    if (duplicate)
                    {
                        continue;
                    }

                    if (scratchHitCount < pulseHitScratchIds.Length)
                    {
                        pulseHitScratchIds[scratchHitCount++] = enemyId;
                    }
                }

                Vector3 enemyPos3 = enemy.transform.position;
                Vector2 radialDelta = new Vector2(enemyPos3.x - center.x, enemyPos3.y - center.y);
                Vector2 knockDir = radialDelta.sqrMagnitude > 1e-8f ? radialDelta.normalized : Vector2.right;
                ApplyWeaponDamage(WeaponConfigSO.EmberNovaId, enemy, 1f, knockDir * knockback);
            }
        }

        private void TickActiveProjectiles(float dt, Vector2 playerPos)
        {
            if (poolService == null || !poolService.IsInitialized || activeProjectileCount <= 0)
            {
                pendingSplitCount = 0;
                return;
            }

            pendingSplitCount = 0;

            for (int i = activeProjectileCount - 1; i >= 0; i--)
            {
                if (i >= activeProjectileCount)
                {
                    continue;
                }

                ActiveProjectileEntry entry = activeProjectiles[i];
                PoolHandle currentHandle = entry.Handle;
                PooledProjectile proj = entry.Projectile;
                if (proj == null || proj.IsPooled || !poolService.IsHandleActive(currentHandle))
                {
                    RemoveTrackedProjectileAt(i);
                    continue;
                }

                proj.AdvanceFlight(dt, playerPos, ReaperScytheReturnCatchRadius);

                Vector3 pos3 = proj.transform.position;
                Vector2 pos2 = new Vector2(pos3.x, pos3.y);

                if (proj.FlightMode == ProjectileFlightMode.RadialPulse)
                {
                    if (proj.Age >= proj.MaxLifetime)
                    {
                        ReleaseTrackedProjectileAt(i);
                    }

                    continue;
                }

                if (IsOutsideArenaBounds(pos2))
                {
                    ReleaseTrackedProjectileAt(i);
                    continue;
                }

                if (proj.FlightMode == ProjectileFlightMode.Linear)
                {
                    if (proj.TraveledDistance >= proj.MaxRange || proj.Age >= proj.MaxLifetime)
                    {
                        ReleaseTrackedProjectileAt(i);
                        continue;
                    }
                }
                else if (proj.FlightMode == ProjectileFlightMode.Boomerang)
                {
                    if (proj.ReachedReturnTarget || proj.Age >= proj.MaxLifetime)
                    {
                        ReleaseTrackedProjectileAt(i);
                        continue;
                    }
                }

                int hitCount = Physics2D.OverlapCircle(pos2, proj.HitRadius, enemyContactFilter, projectileHitBuffer);
                int clampedHits = hitCount < projectileHitBuffer.Length ? hitCount : projectileHitBuffer.Length;
                bool released = false;

                for (int h = 0; h < clampedHits; h++)
                {
                    Collider2D col = projectileHitBuffer[h];
                    if (!TryResolveValidEnemy(col, out PooledEnemy enemy))
                    {
                        continue;
                    }

                    EntityId enemyId = enemy.gameObject.GetEntityId();
                    if (proj.HasHitEntity(enemyId))
                    {
                        continue;
                    }

                    if (!proj.RegisterHitEntity(enemyId))
                    {
                        break;
                    }

                    Vector2 knockback = proj.KnockbackDistance > 0f
                        ? proj.Direction * proj.KnockbackDistance
                        : Vector2.zero;
                    ApplyWeaponDamage(proj.WeaponId, enemy, 1f, knockback);

                    bool shouldSplit = proj.CanSplitOnFirstHit && !proj.IsSplitChild;
                    bool isSynergyEmpowered = proj.IsSynergyEmpowered;
                    if (shouldSplit)
                    {
                        proj.ConsumeSplit();
                    }

                    if (proj.RemainingHits <= 0)
                    {
                        ReleaseTrackedProjectileByHandle(currentHandle);
                        released = true;
                        if (shouldSplit)
                        {
                            QueueLanternSplitSubBolt(pos2, enemyId, isSynergyEmpowered);
                        }

                        break;
                    }

                    if (shouldSplit)
                    {
                        QueueLanternSplitSubBolt(pos2, enemyId, isSynergyEmpowered);
                    }
                }

                if (released)
                {
                    continue;
                }
            }

            for (int s = 0; s < pendingSplitCount; s++)
            {
                PendingSplitSpawn pending = pendingSplitSpawns[s];
                pendingSplitSpawns[s] = default;
                SpawnLanternSplitSubBolt(pending.ImpactPos, pending.ExcludedEnemyId, pending.IsSynergyEmpowered);
            }

            pendingSplitCount = 0;
        }

        private void QueueLanternSplitSubBolt(Vector2 impactPos, EntityId excludedEnemyId, bool synergyEmpowered)
        {
            if (pendingSplitCount >= pendingSplitSpawns.Length)
            {
                return;
            }

            pendingSplitSpawns[pendingSplitCount++] = new PendingSplitSpawn
            {
                ImpactPos = impactPos,
                ExcludedEnemyId = excludedEnemyId,
                IsSynergyEmpowered = synergyEmpowered
            };
        }

        private void SpawnLanternSplitSubBolt(Vector2 impactPos, EntityId excludedEnemyId, bool synergyEmpowered)
        {
            if (poolService == null || !poolService.IsInitialized)
            {
                return;
            }

            int searchHits = Physics2D.OverlapCircle(
                impactPos,
                LanternBoltSplitSearchRadius,
                enemyContactFilter,
                splitSearchBuffer);
            int clampedCount = searchHits < splitSearchBuffer.Length ? searchHits : splitSearchBuffer.Length;

            PooledEnemy nearestSecondary = null;
            float bestDistSqr = float.MaxValue;

            for (int i = 0; i < clampedCount; i++)
            {
                Collider2D col = splitSearchBuffer[i];
                if (!TryResolveValidEnemy(col, out PooledEnemy candidate))
                {
                    continue;
                }

                if (candidate.gameObject.GetEntityId() == excludedEnemyId)
                {
                    continue;
                }

                Vector3 candPos = candidate.transform.position;
                float dx = candPos.x - impactPos.x;
                float dy = candPos.y - impactPos.y;
                float distSqr = dx * dx + dy * dy;
                if (distSqr < bestDistSqr)
                {
                    bestDistSqr = distSqr;
                    nearestSecondary = candidate;
                }
            }

            if (nearestSecondary == null)
            {
                return;
            }

            Vector3 targetPos3 = nearestSecondary.transform.position;
            Vector2 delta = new Vector2(targetPos3.x - impactPos.x, targetPos3.y - impactPos.y);
            Vector2 splitDir = delta.sqrMagnitude > 1e-8f ? delta.normalized : Vector2.right;

            if (TryAcquireTrackedProjectile(impactPos, out PooledProjectile splitProj))
            {
                splitProj.ConfigureLinear(
                    WeaponConfigSO.LanternBoltId,
                    splitDir,
                    LanternBoltSpeed,
                    LanternBoltSplitSearchRadius,
                    LanternBoltHitRadius,
                    maxHitCount: 1,
                    knockback: 0f,
                    allowSplitOnFirstHit: false,
                    splitChild: true,
                    synergyEmpowered: synergyEmpowered,
                    visualScale: 0.85f);
                splitProj.IgnoreEntity(excludedEnemyId);
                TryFindWeaponConfig(WeaponConfigSO.LanternBoltId, out WeaponConfigSO boltCfg);
                splitProj.ApplyPresentation(
                    WeaponConfigSO.CreatePresentation(boltCfg, synergyEmpowered),
                    synergyEmpowered);
            }
        }

        private bool TryAcquireTrackedProjectile(Vector2 spawnPos, out PooledProjectile projectile)
        {
            projectile = null;
            if (poolService == null || !poolService.IsInitialized)
            {
                return false;
            }

            if (!poolService.TryAcquireProjectile(spawnPos, out PoolHandle handle, out PooledProjectile acquired) || acquired == null)
            {
                return false;
            }

            if (activeProjectileCount >= activeProjectiles.Length)
            {
                PruneInactiveTrackedProjectiles();
            }

            if (activeProjectileCount < activeProjectiles.Length)
            {
                activeProjectiles[activeProjectileCount++] = new ActiveProjectileEntry
                {
                    Handle = handle,
                    Projectile = acquired
                };
            }

            projectile = acquired;
            return true;
        }

        private void PruneInactiveTrackedProjectiles()
        {
            if (poolService == null || !poolService.IsInitialized)
            {
                activeProjectileCount = 0;
                return;
            }

            for (int i = activeProjectileCount - 1; i >= 0; i--)
            {
                ActiveProjectileEntry entry = activeProjectiles[i];
                if (entry.Projectile == null || entry.Projectile.IsPooled || !poolService.IsHandleActive(entry.Handle))
                {
                    RemoveTrackedProjectileAt(i);
                }
            }
        }

        private void ReleaseTrackedProjectileByHandle(PoolHandle handle)
        {
            for (int i = activeProjectileCount - 1; i >= 0; i--)
            {
                if (activeProjectiles[i].Handle.Equals(handle))
                {
                    ReleaseTrackedProjectileAt(i);
                    return;
                }
            }

            if (poolService != null && poolService.IsInitialized && handle.IsValid && poolService.IsHandleActive(handle))
            {
                poolService.Release(handle);
            }
        }

        private void ReleaseTrackedProjectileAt(int index)
        {
            ActiveProjectileEntry entry = activeProjectiles[index];
            RemoveTrackedProjectileAt(index);

            if (poolService != null && poolService.IsInitialized && entry.Handle.IsValid)
            {
                poolService.Release(entry.Handle);
            }
        }

        private void RemoveTrackedProjectileAt(int index)
        {
            int lastIndex = --activeProjectileCount;
            activeProjectiles[index] = activeProjectiles[lastIndex];
            activeProjectiles[lastIndex] = default;
        }

        private void ReleaseAllTrackedProjectiles()
        {
            if (poolService != null && poolService.IsInitialized)
            {
                for (int i = activeProjectileCount - 1; i >= 0; i--)
                {
                    ActiveProjectileEntry entry = activeProjectiles[i];
                    if (entry.Handle.IsValid)
                    {
                        poolService.Release(entry.Handle);
                    }

                    activeProjectiles[i] = default;
                }
            }
            else
            {
                Array.Clear(activeProjectiles, 0, activeProjectileCount);
            }

            activeProjectileCount = 0;
        }

        private bool IsOutsideArenaBounds(Vector2 worldPos)
        {
            if (arenaBounds != null)
            {
                return !arenaBounds.ContainsPoint(worldPos);
            }

            return worldPos.x < -ArenaBounds.DefaultHalfWidth ||
                   worldPos.x > ArenaBounds.DefaultHalfWidth ||
                   worldPos.y < -ArenaBounds.DefaultHalfHeight ||
                   worldPos.y > ArenaBounds.DefaultHalfHeight;
        }

        private Vector2 ResolvePlayerPosition()
        {
            if (playerTransform != null)
            {
                Vector3 pos = playerTransform.position;
                return new Vector2(pos.x, pos.y);
            }

            if (playerMovement != null)
            {
                Vector3 pos = playerMovement.transform.position;
                return new Vector2(pos.x, pos.y);
            }

            Vector3 selfPos = transform.position;
            return new Vector2(selfPos.x, selfPos.y);
        }

        private Vector2 ResolveFacingDirection()
        {
            if (playerMovement != null)
            {
                Vector2 facing = playerMovement.FacingDirection;
                if (facing.sqrMagnitude > 1e-8f)
                {
                    return facing.normalized;
                }
            }

            return Vector2.right;
        }

        private void EnsureEnemyContactFilterInitialized()
        {
            if (contactFilterInitialized)
            {
                return;
            }

            int enemyLayer = LayerMask.NameToLayer(PooledEnemy.EnemyLayerName);
            enemyContactFilter = new ContactFilter2D
            {
                useTriggers = true,
                useLayerMask = enemyLayer >= 0,
                layerMask = enemyLayer >= 0 ? (1 << enemyLayer) : Physics2D.AllLayers
            };
            contactFilterInitialized = true;
        }

        private static bool TryResolveValidEnemy(Collider2D col, out PooledEnemy enemy)
        {
            if (col == null || !col.enabled || !col.gameObject.activeInHierarchy)
            {
                enemy = null;
                return false;
            }

            if (!col.TryGetComponent(out enemy))
            {
                enemy = col.GetComponentInParent<PooledEnemy>();
            }

            if (enemy == null || enemy.IsPooled || enemy.IsDead || !enemy.gameObject.activeInHierarchy)
            {
                enemy = null;
                return false;
            }

            return true;
        }

        private static Vector2 RotateDirection(Vector2 dir, float degrees)
        {
            if (Mathf.Abs(degrees) <= 0.0001f)
            {
                return dir;
            }

            float rad = degrees * Mathf.Deg2Rad;
            float cos = Mathf.Cos(rad);
            float sin = Mathf.Sin(rad);
            return new Vector2(dir.x * cos - dir.y * sin, dir.x * sin + dir.y * cos);
        }

        private void DestroyOwnedCatalogAssets()
        {
            for (int i = ownedRuntimeWeapons.Count - 1; i >= 0; i--)
            {
                if (ownedRuntimeWeapons[i] != null)
                {
                    DestroyRuntimeAsset(ownedRuntimeWeapons[i]);
                }
            }

            ownedRuntimeWeapons.Clear();

            for (int i = ownedRuntimePassives.Count - 1; i >= 0; i--)
            {
                if (ownedRuntimePassives[i] != null)
                {
                    DestroyRuntimeAsset(ownedRuntimePassives[i]);
                }
            }

            ownedRuntimePassives.Clear();
        }

        private static float SanitizeNonNegative(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value <= 0f)
            {
                return 0f;
            }

            return value;
        }

        private static void DestroyRuntimeAsset(ScriptableObject asset)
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
}
