using System;
using System.Collections.Generic;
using LastSpark.Foundation.Events;
using UnityEngine;

namespace LastSpark.Foundation.Pooling
{
    /// <summary>
    /// Identifies the four pre-warmed object pool categories managed by <see cref="ObjectPoolService"/>.
    /// </summary>
    public enum PoolCategory
    {
        /// <summary>Unified <c>PooledEnemy</c> instances (regular + Elite/Boss priority slots).</summary>
        Enemy = 0,

        /// <summary>Weapon projectile instances.</summary>
        Projectile = 1,

        /// <summary>XP Soul Gem instances (zero physics or Light2D components).</summary>
        Gem = 2,

        /// <summary>VFX and floating damage text instances.</summary>
        Vfx = 3
    }

    /// <summary>
    /// Pre-warms all configured gameplay and VFX object pools (default 320 slots) in <see cref="Awake"/>
    /// under four dedicated child containers so active combat incurs zero runtime <c>Instantiate</c>/<c>Destroy</c> calls.
    /// Tracks slots with Unity 6.6 <see cref="EntityId"/> keys and <see cref="PoolHandle"/> generation guards
    /// for safe double-release protection and deterministic <see cref="ReleaseAll"/> teardown.
    /// </summary>
    /// <remarks>
    /// All pool state is stored per-instance (no mutable static caches), keeping repeated scene loads and
    /// Unity 6.6 skipped Domain Reload Play Mode sessions clean.
    /// </remarks>
    /// <example>
    /// <code>
    /// var host = new GameObject("ObjectPoolService");
    /// host.SetActive(false);
    /// var poolService = host.AddComponent&lt;ObjectPoolService&gt;();
    /// poolService.Configure(PoolConfigSO.CreateDefaultRuntimeInstance());
    /// host.SetActive(true); // Triggers Awake() -> InitializePools() -> 320 inactive slots ready
    ///
    /// PooledEnemy enemy = poolService.AcquireEnemy(new Vector2(4f, 0f));
    /// if (enemy != null &amp;&amp; poolService.TryGetHandle(enemy.gameObject, out PoolHandle handle))
    /// {
    ///     poolService.Release(handle);
    /// }
    /// </code>
    /// </example>
    public sealed class ObjectPoolService : MonoBehaviour
    {
        private struct PoolSlot
        {
            public EntityId Id;
            public GameObject Instance;
            public IPoolable Poolable;
            public PooledEnemy Enemy;
            public PooledProjectile Projectile;
            public PooledXpGem Gem;
            public PooledVfx Vfx;
            public PoolCategory Category;
            public uint GenerationId;
            public bool IsActive;
            public bool IsPriorityEnemy;
            public int ActiveListIndex;
            public int CategoryActiveIndex;
            public int PrevFifoSlot;
            public int NextFifoSlot;
        }

        [Header("Configuration")]
        [SerializeField]
        private PoolConfigSO config;

        [Header("Prefabs (Optional in Headless Tests)")]
        [SerializeField]
        private GameObject enemyPrefab;

        [SerializeField]
        private GameObject projectilePrefab;

        [SerializeField]
        private GameObject gemPrefab;

        [SerializeField]
        private GameObject vfxPrefab;

        [Header("Category Containers")]
        [SerializeField]
        private Transform enemyParent;

        [SerializeField]
        private Transform projectileParent;

        [SerializeField]
        private Transform gemParent;

        [SerializeField]
        private Transform vfxParent;

        private GameObject[] enemyInstances;
        private GameObject[] projectileInstances;
        private GameObject[] gemInstances;
        private GameObject[] vfxInstances;

        private Queue<int> availableEnemies;
        private Queue<int> availableProjectiles;
        private Queue<int> availableGems;
        private Queue<int> availableVfx;

        private PoolSlot[] allSlots;
        private Dictionary<EntityId, int> slotIndexByEntityId;
        private List<int> activeSlotIndices;
        private List<int> activeEnemySlotIndices;
        private List<int> activeGemSlotIndices;

        private int projectileFifoHead = -1;
        private int projectileFifoTail = -1;
        private int vfxFifoHead = -1;
        private int vfxFifoTail = -1;

        private int activeRegularEnemyCount;
        private int activePriorityEnemyCount;

        private bool isInitialized;
        private bool ownsRuntimeConfig;

        /// <summary>
        /// Raised when <see cref="SpawnOrMergeGem(Vector2, int, out int, out PoolHandle, out PooledXpGem)"/>
        /// cannot absorb all incoming XP because every active XP Soul Gem has reached <see cref="PoolConfigSO.MaxGemXpCap"/>.
        /// Cleared automatically in <c>OnDestroy</c>.
        /// </summary>
        public event Action<int> OnDirectOverflowXp;

        /// <summary>Whether <see cref="InitializePools"/> has completed pre-warming.</summary>
        public bool IsInitialized => isInitialized;

        /// <summary>Active <see cref="PoolConfigSO"/> governing pool capacities.</summary>
        public PoolConfigSO Config => config;

        /// <summary>Dedicated parent transform holding pre-warmed enemy instances.</summary>
        public Transform EnemyParent => enemyParent;

        /// <summary>Dedicated parent transform holding pre-warmed projectile instances.</summary>
        public Transform ProjectileParent => projectileParent;

        /// <summary>Dedicated parent transform holding pre-warmed XP Soul Gem instances.</summary>
        public Transform GemParent => gemParent;

        /// <summary>Dedicated parent transform holding pre-warmed VFX instances.</summary>
        public Transform VfxParent => vfxParent;

        /// <summary>Total pre-warmed enemy slots.</summary>
        public int PrewarmedEnemyCount => enemyInstances != null ? enemyInstances.Length : 0;

        /// <summary>Total pre-warmed projectile slots.</summary>
        public int PrewarmedProjectileCount => projectileInstances != null ? projectileInstances.Length : 0;

        /// <summary>Total pre-warmed XP Soul Gem slots.</summary>
        public int PrewarmedGemCount => gemInstances != null ? gemInstances.Length : 0;

        /// <summary>Total pre-warmed VFX slots.</summary>
        public int PrewarmedVfxCount => vfxInstances != null ? vfxInstances.Length : 0;

        /// <summary>Total pre-warmed slots across all four categories (320 with default config).</summary>
        public int TotalPrewarmedCount =>
            PrewarmedEnemyCount + PrewarmedProjectileCount + PrewarmedGemCount + PrewarmedVfxCount;

        /// <summary>Count of currently available (inactive/pooled) enemy instances.</summary>
        public int AvailableEnemyCount => availableEnemies != null ? availableEnemies.Count : 0;

        /// <summary>Count of currently available (inactive/pooled) projectile instances.</summary>
        public int AvailableProjectileCount => availableProjectiles != null ? availableProjectiles.Count : 0;

        /// <summary>Count of currently available (inactive/pooled) XP Soul Gem instances.</summary>
        public int AvailableGemCount => availableGems != null ? availableGems.Count : 0;

        /// <summary>Count of currently available (inactive/pooled) VFX instances.</summary>
        public int AvailableVfxCount => availableVfx != null ? availableVfx.Count : 0;

        /// <summary>Total available (inactive/pooled) instances across all four categories.</summary>
        public int TotalAvailableCount =>
            AvailableEnemyCount + AvailableProjectileCount + AvailableGemCount + AvailableVfxCount;

        /// <summary>Count of currently active (acquired) enemy instances.</summary>
        public int ActiveEnemyCount => PrewarmedEnemyCount - AvailableEnemyCount;

        /// <summary>Count of currently active regular (non-priority) enemy instances.</summary>
        public int ActiveRegularEnemyCount => activeRegularEnemyCount;

        /// <summary>Count of currently active Elite/Boss priority enemy instances.</summary>
        public int ActivePriorityEnemyCount => activePriorityEnemyCount;

        /// <summary>Count of currently active (acquired) projectile instances.</summary>
        public int ActiveProjectileCount => PrewarmedProjectileCount - AvailableProjectileCount;

        /// <summary>Count of currently active (acquired) XP Soul Gem instances.</summary>
        public int ActiveGemCount => PrewarmedGemCount - AvailableGemCount;

        /// <summary>Count of currently active (acquired) VFX instances.</summary>
        public int ActiveVfxCount => PrewarmedVfxCount - AvailableVfxCount;

        /// <summary>Total active (acquired) instances across all four categories.</summary>
        public int TotalActiveCount =>
            ActiveEnemyCount + ActiveProjectileCount + ActiveGemCount + ActiveVfxCount;

        private void Awake()
        {
            InitializePools();
        }

        private void OnDestroy()
        {
            if (isInitialized)
            {
                ReleaseAll();
            }

            if (ownsRuntimeConfig && config != null)
            {
                DestroyRuntimeConfig(config);
                config = null;
                ownsRuntimeConfig = false;
            }

            enemyInstances = null;
            projectileInstances = null;
            gemInstances = null;
            vfxInstances = null;

            availableEnemies = null;
            availableProjectiles = null;
            availableGems = null;
            availableVfx = null;

            allSlots = null;
            slotIndexByEntityId = null;
            activeSlotIndices = null;
            activeEnemySlotIndices = null;
            activeGemSlotIndices = null;
            projectileFifoHead = -1;
            projectileFifoTail = -1;
            vfxFifoHead = -1;
            vfxFifoTail = -1;
            activeRegularEnemyCount = 0;
            activePriorityEnemyCount = 0;
            OnDirectOverflowXp = null;
            isInitialized = false;
        }

        /// <summary>
        /// Assigns configuration and optional prefabs prior to <see cref="InitializePools"/>.
        /// Intended for programmatic scene wiring and headless test setup on an inactive <see cref="GameObject"/>.
        /// </summary>
        /// <param name="poolConfig">Pool capacity configuration asset. Required non-null.</param>
        /// <param name="enemy">Optional unified <c>PooledEnemy</c> prefab.</param>
        /// <param name="projectile">Optional projectile prefab.</param>
        /// <param name="gem">Optional XP Soul Gem prefab (must contain zero physics or Light2D components).</param>
        /// <param name="vfx">Optional VFX / damage text prefab.</param>
        public void Configure(
            PoolConfigSO poolConfig,
            GameObject enemy = null,
            GameObject projectile = null,
            GameObject gem = null,
            GameObject vfx = null)
        {
            if (isInitialized)
            {
                Debug.LogWarning("[ObjectPoolService] Configure ignored after pools have already been initialized.");
                return;
            }

            if (poolConfig == null)
            {
                throw new ArgumentNullException(nameof(poolConfig));
            }

            if (ownsRuntimeConfig && config != null && config != poolConfig)
            {
                DestroyRuntimeConfig(config);
            }

            config = poolConfig;
            ownsRuntimeConfig = false;
            enemyPrefab = enemy;
            projectilePrefab = projectile;
            gemPrefab = gem;
            vfxPrefab = vfx;
        }

        /// <summary>
        /// Pre-warms all four object pools according to <see cref="Config"/> and places inactive instances under
        /// their dedicated child containers. Safe and idempotent if called multiple times after initialization.
        /// </summary>
        public void InitializePools()
        {
            if (isInitialized)
            {
                return;
            }

            if (config == null)
            {
                config = PoolConfigSO.CreateDefaultRuntimeInstance();
                ownsRuntimeConfig = true;
            }

            ValidateGemPrefabConfiguration();
            EnsureCategoryContainers();

            int enemyCount = config.PrewarmEnemyCount;
            int projectileCount = config.PrewarmProjectileCount;
            int gemCount = config.PrewarmGemCount;
            int vfxCount = config.PrewarmVfxCount;
            int totalCount = enemyCount + projectileCount + gemCount + vfxCount;

            allSlots = new PoolSlot[totalCount];
            slotIndexByEntityId = new Dictionary<EntityId, int>(totalCount);
            activeSlotIndices = new List<int>(totalCount);
            activeEnemySlotIndices = new List<int>(enemyCount);
            activeGemSlotIndices = new List<int>(gemCount);
            projectileFifoHead = -1;
            projectileFifoTail = -1;
            vfxFifoHead = -1;
            vfxFifoTail = -1;
            activeRegularEnemyCount = 0;
            activePriorityEnemyCount = 0;

            int nextGlobalIndex = 0;
            enemyInstances = PrewarmCategory(
                PoolCategory.Enemy, enemyPrefab, enemyParent, "PooledEnemy", enemyCount,
                ref nextGlobalIndex, out availableEnemies);
            projectileInstances = PrewarmCategory(
                PoolCategory.Projectile, projectilePrefab, projectileParent, "PooledProjectile", projectileCount,
                ref nextGlobalIndex, out availableProjectiles);
            gemInstances = PrewarmCategory(
                PoolCategory.Gem, gemPrefab, gemParent, "PooledGem", gemCount,
                ref nextGlobalIndex, out availableGems);
            vfxInstances = PrewarmCategory(
                PoolCategory.Vfx, vfxPrefab, vfxParent, "PooledVfx", vfxCount,
                ref nextGlobalIndex, out availableVfx);

            isInitialized = true;
        }

        /// <summary>
        /// Acquires an available regular <see cref="PooledEnemy"/> at <paramref name="position"/>,
        /// resetting all <see cref="IPoolable"/> state and applying an optional baseline material.
        /// Returns <c>null</c> if the pool is uninitialized or the regular enemy cap is reached.
        /// </summary>
        /// <param name="position">World-space spawn position.</param>
        /// <param name="defaultMaterial">Optional baseline material cached on the enemy for hit-flash restoration.</param>
        /// <returns>The activated <see cref="PooledEnemy"/> instance, or <c>null</c> when unavailable.</returns>
        public PooledEnemy AcquireEnemy(Vector2 position, Material defaultMaterial = null)
        {
            if (!AcquireSlotInternal(
                    PoolCategory.Enemy,
                    position,
                    configOverride: null,
                    defaultMaterialOverride: defaultMaterial,
                    isPriorityRequest: false,
                    cameraCenter: Vector2.zero,
                    out _,
                    out _,
                    out int slotIndex))
            {
                return null;
            }

            return allSlots[slotIndex].Enemy;
        }

        /// <summary>
        /// Acquires an enemy configured by <paramref name="enemyConfig"/> at <paramref name="spawnPos"/>.
        /// Priority archetypes (Elite/Boss) use reserved slots and, when full (120/120), evict the farthest
        /// non-Boss enemy (regular before Elite) from <paramref name="cameraCenter"/> without emitting <c>OnEnemyKilled</c>.
        /// </summary>
        /// <param name="enemyConfig">Immutable <see cref="EnemyConfigSO"/> defining archetype and priority flag.</param>
        /// <param name="spawnPos">World-space spawn position.</param>
        /// <param name="cameraCenter">Reference camera center used to pick the farthest eviction candidate when full.</param>
        /// <param name="defaultMaterial">Optional baseline material cached on the enemy for hit-flash restoration.</param>
        /// <returns>The activated <see cref="PooledEnemy"/> instance, or <c>null</c> when unavailable.</returns>
        public PooledEnemy AcquireEnemy(
            EnemyConfigSO enemyConfig,
            Vector2 spawnPos,
            Vector2 cameraCenter = default,
            Material defaultMaterial = null)
        {
            if (!TryAcquireEnemy(enemyConfig, spawnPos, cameraCenter, out _, out PooledEnemy enemy, defaultMaterial))
            {
                return null;
            }

            return enemy;
        }

        /// <summary>
        /// Acquires an enemy at <paramref name="spawnPos"/> with an explicit priority flag.
        /// Regular spawns (<paramref name="isPriority"/> = <c>false</c>) return <c>null</c> at <see cref="PoolConfigSO.RegularEnemyCap"/>;
        /// priority spawns (<paramref name="isPriority"/> = <c>true</c>) use reserved slots or evict the farthest non-Boss enemy
        /// from <paramref name="cameraCenter"/> without emitting <c>OnEnemyKilled</c>.
        /// </summary>
        /// <param name="spawnPos">World-space spawn position.</param>
        /// <param name="isPriority">Whether this spawn is an Elite/Boss priority spawn.</param>
        /// <param name="cameraCenter">Reference camera center used to pick the farthest eviction candidate when full.</param>
        /// <param name="defaultMaterial">Optional baseline material override.</param>
        /// <returns>The activated <see cref="PooledEnemy"/> instance, or <c>null</c> when unavailable.</returns>
        public PooledEnemy AcquireEnemy(
            Vector2 spawnPos,
            bool isPriority,
            Vector2 cameraCenter = default,
            Material defaultMaterial = null)
        {
            if (!TryAcquireEnemy(spawnPos, isPriority, cameraCenter, out _, out PooledEnemy enemy, enemyConfig: null, defaultMaterial))
            {
                return null;
            }

            return enemy;
        }

        /// <summary>
        /// Attempts to acquire an available <see cref="PooledEnemy"/> along with its stale-safe <see cref="PoolHandle"/>.
        /// Uses <see cref="Vector2.zero"/> as the reference camera center when priority eviction is triggered.
        /// </summary>
        /// <param name="position">World-space spawn position.</param>
        /// <param name="handle">Outputs the checkout <see cref="PoolHandle"/>, or <see cref="PoolHandle.Invalid"/>.</param>
        /// <param name="enemy">Outputs the activated <see cref="PooledEnemy"/>, or <c>null</c>.</param>
        /// <param name="enemyConfig">Optional immutable <see cref="EnemyConfigSO"/> to apply prior to <c>OnAcquire()</c>.</param>
        /// <param name="defaultMaterial">Optional baseline material override.</param>
        /// <returns><c>true</c> if an enemy slot was acquired; otherwise <c>false</c>.</returns>
        public bool TryAcquireEnemy(
            Vector2 position,
            out PoolHandle handle,
            out PooledEnemy enemy,
            EnemyConfigSO enemyConfig = null,
            Material defaultMaterial = null)
        {
            bool isPriority = IsPriorityConfig(enemyConfig);
            return TryAcquireEnemy(position, isPriority, Vector2.zero, out handle, out enemy, enemyConfig, defaultMaterial);
        }

        /// <summary>
        /// Attempts to acquire an enemy configured by <paramref name="enemyConfig"/> at <paramref name="spawnPos"/>,
        /// evicting the farthest non-Boss enemy from <paramref name="cameraCenter"/> if full and priority.
        /// </summary>
        /// <param name="enemyConfig">Immutable <see cref="EnemyConfigSO"/> defining archetype and priority flag.</param>
        /// <param name="spawnPos">World-space spawn position.</param>
        /// <param name="cameraCenter">Reference camera center used to pick the farthest eviction candidate when full.</param>
        /// <param name="handle">Outputs the checkout <see cref="PoolHandle"/>, or <see cref="PoolHandle.Invalid"/>.</param>
        /// <param name="enemy">Outputs the activated <see cref="PooledEnemy"/>, or <c>null</c>.</param>
        /// <param name="defaultMaterial">Optional baseline material override.</param>
        /// <returns><c>true</c> if an enemy slot was acquired; otherwise <c>false</c>.</returns>
        public bool TryAcquireEnemy(
            EnemyConfigSO enemyConfig,
            Vector2 spawnPos,
            Vector2 cameraCenter,
            out PoolHandle handle,
            out PooledEnemy enemy,
            Material defaultMaterial = null)
        {
            bool isPriority = IsPriorityConfig(enemyConfig);
            return TryAcquireEnemy(spawnPos, isPriority, cameraCenter, out handle, out enemy, enemyConfig, defaultMaterial);
        }

        /// <summary>
        /// Attempts to acquire an enemy at <paramref name="spawnPos"/> with an explicit priority flag and camera reference.
        /// </summary>
        /// <param name="spawnPos">World-space spawn position.</param>
        /// <param name="isPriority">Whether this spawn is an Elite/Boss priority spawn.</param>
        /// <param name="cameraCenter">Reference camera center used to pick the farthest eviction candidate when full.</param>
        /// <param name="handle">Outputs the checkout <see cref="PoolHandle"/>, or <see cref="PoolHandle.Invalid"/>.</param>
        /// <param name="enemy">Outputs the activated <see cref="PooledEnemy"/>, or <c>null</c>.</param>
        /// <param name="enemyConfig">Optional immutable <see cref="EnemyConfigSO"/> to apply prior to <c>OnAcquire()</c>.</param>
        /// <param name="defaultMaterial">Optional baseline material override.</param>
        /// <returns><c>true</c> if an enemy slot was acquired; otherwise <c>false</c>.</returns>
        public bool TryAcquireEnemy(
            Vector2 spawnPos,
            bool isPriority,
            Vector2 cameraCenter,
            out PoolHandle handle,
            out PooledEnemy enemy,
            EnemyConfigSO enemyConfig = null,
            Material defaultMaterial = null)
        {
            if (!AcquireSlotInternal(
                    PoolCategory.Enemy,
                    spawnPos,
                    enemyConfig,
                    defaultMaterial,
                    isPriority,
                    cameraCenter,
                    out handle,
                    out _,
                    out int slotIndex))
            {
                enemy = null;
                return false;
            }

            enemy = allSlots[slotIndex].Enemy;
            return true;
        }

        /// <summary>
        /// Acquires an active <see cref="PooledProjectile"/> at <paramref name="position"/>,
        /// automatically recycling the oldest active projectile FIFO when the projectile pool is full.
        /// </summary>
        /// <param name="position">World-space spawn position.</param>
        /// <returns>The activated <see cref="PooledProjectile"/>, or <c>null</c> if uninitialized or capacity is zero.</returns>
        public PooledProjectile AcquireProjectile(Vector2 position)
        {
            TryAcquireProjectile(position, out _, out PooledProjectile projectile);
            return projectile;
        }

        /// <summary>
        /// Attempts to acquire an active <see cref="PooledProjectile"/> at <paramref name="position"/>,
        /// recycling the oldest active projectile FIFO when full and invalidating its prior <see cref="PoolHandle"/>.
        /// </summary>
        /// <param name="position">World-space spawn position.</param>
        /// <param name="handle">Outputs the new <see cref="PoolHandle"/>, or <see cref="PoolHandle.Invalid"/>.</param>
        /// <param name="projectile">Outputs the activated <see cref="PooledProjectile"/>, or <c>null</c>.</param>
        /// <returns><c>true</c> if a projectile was acquired; otherwise <c>false</c>.</returns>
        public bool TryAcquireProjectile(Vector2 position, out PoolHandle handle, out PooledProjectile projectile)
        {
            if (!AcquireSlotInternal(
                    PoolCategory.Projectile,
                    position,
                    configOverride: null,
                    defaultMaterialOverride: null,
                    isPriorityRequest: false,
                    cameraCenter: Vector2.zero,
                    out handle,
                    out _,
                    out int slotIndex))
            {
                projectile = null;
                return false;
            }

            projectile = allSlots[slotIndex].Projectile;
            return true;
        }

        /// <summary>
        /// Acquires an active <see cref="PooledVfx"/> at <paramref name="position"/>,
        /// automatically recycling the oldest active VFX instance FIFO when the VFX pool is full.
        /// </summary>
        /// <param name="position">World-space spawn position.</param>
        /// <returns>The activated <see cref="PooledVfx"/>, or <c>null</c> if uninitialized or capacity is zero.</returns>
        public PooledVfx AcquireVfx(Vector2 position)
        {
            TryAcquireVfx(position, out _, out PooledVfx vfx);
            return vfx;
        }

        /// <summary>
        /// Attempts to acquire an active <see cref="PooledVfx"/> at <paramref name="position"/>,
        /// recycling the oldest active VFX instance FIFO when full and invalidating its prior <see cref="PoolHandle"/>.
        /// </summary>
        /// <param name="position">World-space spawn position.</param>
        /// <param name="handle">Outputs the new <see cref="PoolHandle"/>, or <see cref="PoolHandle.Invalid"/>.</param>
        /// <param name="vfx">Outputs the activated <see cref="PooledVfx"/>, or <c>null</c>.</param>
        /// <returns><c>true</c> if a VFX instance was acquired; otherwise <c>false</c>.</returns>
        public bool TryAcquireVfx(Vector2 position, out PoolHandle handle, out PooledVfx vfx)
        {
            if (!AcquireSlotInternal(
                    PoolCategory.Vfx,
                    position,
                    configOverride: null,
                    defaultMaterialOverride: null,
                    isPriorityRequest: false,
                    cameraCenter: Vector2.zero,
                    out handle,
                    out _,
                    out int slotIndex))
            {
                vfx = null;
                return false;
            }

            vfx = allSlots[slotIndex].Vfx;
            return true;
        }

        /// <summary>
        /// Configures 2-tier sprites (&lt; 10 vs &gt;= 10 XP) across all pre-warmed XP Soul Gem slots
        /// so <see cref="SpawnOrMergeGem(Vector2, int, out int, out PoolHandle, out PooledXpGem)"/> switches sprites automatically with zero runtime allocations.
        /// </summary>
        /// <param name="smallTierSprite">Sprite used for gems with &lt; 10 XP.</param>
        /// <param name="largeTierSprite">Sprite used for gems with &gt;= 10 XP.</param>
        public void ConfigureGemTierSprites(Sprite smallTierSprite, Sprite largeTierSprite)
        {
            if (!isInitialized || gemInstances == null)
            {
                return;
            }

            for (int i = 0; i < gemInstances.Length; i++)
            {
                GameObject instance = gemInstances[i];
                if (instance == null)
                {
                    continue;
                }

                PooledXpGem gem = instance.GetComponent<PooledXpGem>();
                if (gem != null)
                {
                    gem.ConfigureTierSprites(smallTierSprite, largeTierSprite);
                }
            }
        }

        /// <summary>
        /// Zero-allocation accessor returning the active <see cref="PooledXpGem"/> and its <see cref="PoolHandle"/>
        /// at <paramref name="activeIndex"/> (<c>0 &lt;= activeIndex &lt; ActiveGemCount</c>).
        /// Iterate backwards (<c>ActiveGemCount - 1</c> down to <c>0</c>) when releasing gems during iteration.
        /// </summary>
        /// <param name="activeIndex">Index into the active gem list.</param>
        /// <param name="gem">Outputs the active <see cref="PooledXpGem"/>, or <c>null</c>.</param>
        /// <param name="handle">Outputs the valid <see cref="PoolHandle"/>, or <see cref="PoolHandle.Invalid"/>.</param>
        /// <returns><c>true</c> if an active gem exists at <paramref name="activeIndex"/>.</returns>
        public bool TryGetActiveGemAt(int activeIndex, out PooledXpGem gem, out PoolHandle handle)
        {
            gem = null;
            handle = PoolHandle.Invalid;

            if (!isInitialized || activeGemSlotIndices == null || activeIndex < 0 || activeIndex >= activeGemSlotIndices.Count)
            {
                return false;
            }

            int slotIndex = activeGemSlotIndices[activeIndex];
            ref PoolSlot slot = ref allSlots[slotIndex];
            if (!slot.IsActive || slot.Gem == null)
            {
                return false;
            }

            gem = slot.Gem;
            handle = new PoolHandle(slot.Id, slot.GenerationId);
            return true;
        }

        /// <summary>
        /// Spawns a new XP Soul Gem at <paramref name="position"/> or, when all gem slots are active,
        /// merges <paramref name="incomingXp"/> into the nearest non-full active gem(s) up to <see cref="PoolConfigSO.MaxGemXpCap"/> (9999).
        /// </summary>
        /// <param name="position">World-space drop position.</param>
        /// <param name="incomingXp">Positive XP amount to store or merge.</param>
        /// <returns>Remaining unmerged XP to grant directly when all active gems have reached 9999 XP.</returns>
        public int SpawnOrMergeGem(Vector2 position, int incomingXp)
        {
            SpawnOrMergeGem(position, incomingXp, out int directOverflowXp, out _, out _);
            return directOverflowXp;
        }

        /// <summary>
        /// Spawns or merges an XP Soul Gem at <paramref name="position"/>, returning the primary updated gem
        /// and any unmerged <paramref name="directOverflowXp"/> when all active gems reach 9999 XP.
        /// </summary>
        /// <param name="position">World-space drop position.</param>
        /// <param name="incomingXp">Positive XP amount to store or merge.</param>
        /// <param name="directOverflowXp">Outputs any unmerged XP when all active gems are saturated at 9999 XP.</param>
        /// <returns>The primary spawned or merged <see cref="PooledXpGem"/>, or <c>null</c> if ignored or all gems are full.</returns>
        public PooledXpGem SpawnOrMergeGem(Vector2 position, int incomingXp, out int directOverflowXp)
        {
            SpawnOrMergeGem(position, incomingXp, out directOverflowXp, out _, out PooledXpGem gem);
            return gem;
        }

        /// <summary>
        /// Spawns new XP Soul Gem(s) while free slots remain; when all <see cref="PoolConfigSO.MaxActiveGems"/> (80) slots
        /// are active, merges <paramref name="incomingXp"/> into the nearest non-full gem up to <see cref="PoolConfigSO.MaxGemXpCap"/> (9999),
        /// spilling excess into subsequent non-full active gems and outputting any unabsorbable remainder in <paramref name="directOverflowXp"/>.
        /// </summary>
        /// <param name="position">World-space drop position.</param>
        /// <param name="incomingXp">Positive XP amount to store or merge.</param>
        /// <param name="directOverflowXp">Outputs any unmerged XP when all active gems reach 9999 XP.</param>
        /// <param name="handle">Outputs the <see cref="PoolHandle"/> of the primary spawned or merged gem, or <see cref="PoolHandle.Invalid"/>.</param>
        /// <param name="gem">Outputs the primary spawned or merged <see cref="PooledXpGem"/>, or <c>null</c>.</param>
        /// <returns><c>true</c> if at least 1 XP was stored in a pooled gem; <c>false</c> if <paramref name="incomingXp"/> &lt;= 0 or all gems were already at 9999 XP.</returns>
        public bool SpawnOrMergeGem(
            Vector2 position,
            int incomingXp,
            out int directOverflowXp,
            out PoolHandle handle,
            out PooledXpGem gem)
        {
            directOverflowXp = 0;
            handle = PoolHandle.Invalid;
            gem = null;

            if (!isInitialized || incomingXp <= 0)
            {
                return false;
            }

            int gemCap = config != null ? config.MaxGemXpCap : PoolConfigSO.DefaultMaxGemXpCap;
            int remainingXp = incomingXp;
            bool anyGemUpdated = false;

            while (remainingXp > 0 && availableGems != null && availableGems.Count > 0)
            {
                if (!AcquireSlotInternal(
                        PoolCategory.Gem,
                        position,
                        configOverride: null,
                        defaultMaterialOverride: null,
                        isPriorityRequest: false,
                        cameraCenter: Vector2.zero,
                        out PoolHandle acquiredHandle,
                        out _,
                        out int slotIndex))
                {
                    break;
                }

                PooledXpGem acquiredGem = allSlots[slotIndex].Gem;
                int granted = Mathf.Min(remainingXp, gemCap);
                if (acquiredGem != null)
                {
                    acquiredGem.SetXpAmount(granted, gemCap);
                }

                remainingXp -= granted;
                if (!anyGemUpdated)
                {
                    handle = acquiredHandle;
                    gem = acquiredGem;
                    anyGemUpdated = true;
                }
            }

            while (remainingXp > 0 && activeGemSlotIndices != null)
            {
                int nearestSlotIndex = FindNearestNonFullGemSlot(position, gemCap);
                if (nearestSlotIndex < 0)
                {
                    break;
                }

                ref PoolSlot targetSlot = ref allSlots[nearestSlotIndex];
                int absorbed = targetSlot.Gem.TryAddXp(remainingXp, gemCap);
                if (absorbed <= 0)
                {
                    break;
                }

                remainingXp -= absorbed;
                if (!anyGemUpdated)
                {
                    handle = new PoolHandle(targetSlot.Id, targetSlot.GenerationId);
                    gem = targetSlot.Gem;
                    anyGemUpdated = true;
                }
            }

            directOverflowXp = remainingXp;
            if (directOverflowXp > 0)
            {
                OnDirectOverflowXp?.Invoke(directOverflowXp);
            }

            return anyGemUpdated;
        }

        /// <summary>
        /// Acquires an available pooled <see cref="GameObject"/> from <paramref name="category"/> at <paramref name="position"/>,
        /// returning both the activated instance and its <see cref="PoolHandle"/>.
        /// </summary>
        /// <param name="category">Target pool category.</param>
        /// <param name="position">World-space spawn position.</param>
        /// <param name="handle">Outputs the checkout <see cref="PoolHandle"/>, or <see cref="PoolHandle.Invalid"/>.</param>
        /// <returns>The activated <see cref="GameObject"/>, or <c>null</c> if unavailable.</returns>
        public GameObject Acquire(PoolCategory category, Vector2 position, out PoolHandle handle)
        {
            TryAcquire(category, position, out handle, out GameObject instance);
            return instance;
        }

        /// <summary>
        /// Attempts to acquire an available pooled <see cref="GameObject"/> from <paramref name="category"/> at <paramref name="position"/>.
        /// Projectiles and VFX automatically recycle the oldest active instance FIFO when exhausted;
        /// regular enemies and gems return <c>false</c> when at capacity.
        /// </summary>
        /// <param name="category">Target pool category.</param>
        /// <param name="position">World-space spawn position.</param>
        /// <param name="handle">Outputs the checkout <see cref="PoolHandle"/>, or <see cref="PoolHandle.Invalid"/>.</param>
        /// <param name="instance">Outputs the activated <see cref="GameObject"/>, or <c>null</c>.</param>
        /// <returns><c>true</c> if a slot was acquired; otherwise <c>false</c>.</returns>
        public bool TryAcquire(PoolCategory category, Vector2 position, out PoolHandle handle, out GameObject instance)
        {
            return AcquireSlotInternal(
                category,
                position,
                configOverride: null,
                defaultMaterialOverride: null,
                isPriorityRequest: false,
                cameraCenter: Vector2.zero,
                out handle,
                out instance,
                out _);
        }

        /// <summary>
        /// Releases the pooled object referenced by <paramref name="handle"/>.
        /// Safe no-op when <paramref name="handle"/> is invalid, already pooled, or stale from a prior generation.
        /// </summary>
        /// <param name="handle">Checkout handle returned by <c>Acquire</c> or <see cref="TryGetHandle"/>.</param>
        /// <returns><c>true</c> if the active instance was released; <c>false</c> if ignored as a no-op.</returns>
        public bool Release(PoolHandle handle)
        {
            if (!isInitialized || !handle.IsValid || slotIndexByEntityId == null)
            {
                return false;
            }

            if (!slotIndexByEntityId.TryGetValue(handle.Id, out int slotIndex))
            {
                return false;
            }

            ref PoolSlot slot = ref allSlots[slotIndex];
            if (!slot.IsActive || slot.GenerationId != handle.GenerationId)
            {
                return false;
            }

            ReleaseSlotInternal(slotIndex, removeFromActiveList: true);
            return true;
        }

        /// <summary>
        /// Returns every currently active instance across all four categories back to its pool in reverse acquisition order,
        /// invoking <see cref="IPoolable.OnRelease"/> and leaving <see cref="TotalActiveCount"/> at <c>0</c>.
        /// </summary>
        public void ReleaseAll()
        {
            if (!isInitialized || activeSlotIndices == null)
            {
                return;
            }

            for (int i = activeSlotIndices.Count - 1; i >= 0; i--)
            {
                int slotIndex = activeSlotIndices[i];
                activeSlotIndices.RemoveAt(i);
                allSlots[slotIndex].ActiveListIndex = -1;
                ReleaseSlotInternal(slotIndex, removeFromActiveList: false);
            }

            activeEnemySlotIndices?.Clear();
            activeGemSlotIndices?.Clear();
            projectileFifoHead = -1;
            projectileFifoTail = -1;
            vfxFifoHead = -1;
            vfxFifoTail = -1;
            activeRegularEnemyCount = 0;
            activePriorityEnemyCount = 0;
        }

        /// <summary>
        /// Releases every currently active instance belonging to <paramref name="category"/> back to its pool
        /// with zero heap allocations, invoking <see cref="IPoolable.OnRelease"/> on each.
        /// </summary>
        /// <param name="category">Pool category to drain.</param>
        public void ReleaseAll(PoolCategory category)
        {
            if (!isInitialized || activeSlotIndices == null)
            {
                return;
            }

            for (int i = activeSlotIndices.Count - 1; i >= 0; i--)
            {
                if (i >= activeSlotIndices.Count)
                {
                    continue;
                }

                int slotIndex = activeSlotIndices[i];
                if (allSlots[slotIndex].Category == category)
                {
                    ReleaseSlotInternal(slotIndex, removeFromActiveList: true);
                }
            }
        }

        /// <summary>
        /// Resolves an active pooled <see cref="GameObject"/> from its <see cref="PoolHandle"/> via <see cref="EntityId"/> lookup.
        /// </summary>
        /// <param name="handle">Handle to resolve.</param>
        /// <param name="instance">Outputs the active <see cref="GameObject"/> if valid and active; otherwise <c>null</c>.</param>
        /// <returns><c>true</c> if <paramref name="handle"/> points to a currently active instance in this pool.</returns>
        public bool TryGetPooledObject(PoolHandle handle, out GameObject instance)
        {
            if (!isInitialized || !handle.IsValid || slotIndexByEntityId == null)
            {
                instance = null;
                return false;
            }

            if (!slotIndexByEntityId.TryGetValue(handle.Id, out int slotIndex))
            {
                instance = null;
                return false;
            }

            ref PoolSlot slot = ref allSlots[slotIndex];
            if (!slot.IsActive || slot.GenerationId != handle.GenerationId || slot.Instance == null)
            {
                instance = null;
                return false;
            }

            instance = slot.Instance;
            return true;
        }

        /// <summary>
        /// Looks up the active <see cref="PoolHandle"/> for a pooled <see cref="GameObject"/> using <c>Object.GetEntityId()</c>.
        /// </summary>
        /// <param name="instance">Pooled <see cref="GameObject"/> instance.</param>
        /// <param name="handle">Outputs the current active <see cref="PoolHandle"/>, or <see cref="PoolHandle.Invalid"/>.</param>
        /// <returns><c>true</c> if <paramref name="instance"/> belongs to this pool and is currently active.</returns>
        public bool TryGetHandle(GameObject instance, out PoolHandle handle)
        {
            if (!isInitialized || instance == null || slotIndexByEntityId == null)
            {
                handle = PoolHandle.Invalid;
                return false;
            }

            EntityId entityId = instance.GetEntityId();
            if (!slotIndexByEntityId.TryGetValue(entityId, out int slotIndex))
            {
                handle = PoolHandle.Invalid;
                return false;
            }

            ref PoolSlot slot = ref allSlots[slotIndex];
            if (!slot.IsActive)
            {
                handle = PoolHandle.Invalid;
                return false;
            }

            handle = new PoolHandle(slot.Id, slot.GenerationId);
            return true;
        }

        /// <summary>
        /// Checks whether <paramref name="handle"/> currently refers to an active checkout in this pool.
        /// </summary>
        /// <param name="handle">Handle to validate.</param>
        /// <returns><c>true</c> if active and generation matches; otherwise <c>false</c>.</returns>
        public bool IsHandleActive(PoolHandle handle)
        {
            return TryGetPooledObject(handle, out _);
        }

        /// <summary>
        /// Returns the total pre-warmed capacity for the specified <paramref name="category"/> without allocating.
        /// </summary>
        /// <param name="category">Pool category to inspect.</param>
        /// <returns>Total pre-warmed slot count.</returns>
        public int GetTotalCount(PoolCategory category)
        {
            switch (category)
            {
                case PoolCategory.Enemy:
                    return PrewarmedEnemyCount;
                case PoolCategory.Projectile:
                    return PrewarmedProjectileCount;
                case PoolCategory.Gem:
                    return PrewarmedGemCount;
                case PoolCategory.Vfx:
                    return PrewarmedVfxCount;
                default:
                    return 0;
            }
        }

        /// <summary>
        /// Returns the available (inactive/pooled) slot count for the specified <paramref name="category"/> without allocating.
        /// </summary>
        /// <param name="category">Pool category to inspect.</param>
        /// <returns>Available slot count.</returns>
        public int GetAvailableCount(PoolCategory category)
        {
            switch (category)
            {
                case PoolCategory.Enemy:
                    return AvailableEnemyCount;
                case PoolCategory.Projectile:
                    return AvailableProjectileCount;
                case PoolCategory.Gem:
                    return AvailableGemCount;
                case PoolCategory.Vfx:
                    return AvailableVfxCount;
                default:
                    return 0;
            }
        }

        /// <summary>
        /// Returns the active (acquired) slot count for the specified <paramref name="category"/> without allocating.
        /// </summary>
        /// <param name="category">Pool category to inspect.</param>
        /// <returns>Active slot count.</returns>
        public int GetActiveCount(PoolCategory category)
        {
            switch (category)
            {
                case PoolCategory.Enemy:
                    return ActiveEnemyCount;
                case PoolCategory.Projectile:
                    return ActiveProjectileCount;
                case PoolCategory.Gem:
                    return ActiveGemCount;
                case PoolCategory.Vfx:
                    return ActiveVfxCount;
                default:
                    return 0;
            }
        }

        /// <summary>
        /// Returns the dedicated parent <see cref="Transform"/> for the specified <paramref name="category"/>.
        /// </summary>
        /// <param name="category">Pool category to inspect.</param>
        /// <returns>The category container transform, or <c>null</c> before initialization.</returns>
        public Transform GetCategoryParent(PoolCategory category)
        {
            switch (category)
            {
                case PoolCategory.Enemy:
                    return enemyParent;
                case PoolCategory.Projectile:
                    return projectileParent;
                case PoolCategory.Gem:
                    return gemParent;
                case PoolCategory.Vfx:
                    return vfxParent;
                default:
                    return null;
            }
        }

        /// <summary>
        /// Returns the pre-warmed <see cref="GameObject"/> at <paramref name="index"/> for <paramref name="category"/>
        /// without allocating managed memory.
        /// </summary>
        /// <param name="category">Pool category to inspect.</param>
        /// <param name="index">Zero-based slot index within the pre-warmed backing array.</param>
        /// <returns>The pre-warmed <see cref="GameObject"/> at <paramref name="index"/>.</returns>
        public GameObject GetPooledInstanceAt(PoolCategory category, int index)
        {
            GameObject[] array = GetBackingArray(category);
            if (array == null || index < 0 || index >= array.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            return array[index];
        }

        /// <summary>
        /// Copies all currently active <see cref="PooledEnemy"/> instances into <paramref name="destination"/>
        /// without heap allocation, returning the number of copied active enemies.
        /// </summary>
        /// <param name="destination">Pre-allocated buffer (recommended length <c>&gt;= 120</c>).</param>
        /// <returns>Number of active enemy references written into <paramref name="destination"/>.</returns>
        public int GetActiveEnemiesNonAlloc(PooledEnemy[] destination)
        {
            if (!isInitialized || destination == null || destination.Length == 0 || activeEnemySlotIndices == null)
            {
                return 0;
            }

            int written = 0;
            int activeCount = activeEnemySlotIndices.Count;
            int capacity = destination.Length;
            for (int i = 0; i < activeCount && written < capacity; i++)
            {
                int slotIndex = activeEnemySlotIndices[i];
                PooledEnemy enemy = allSlots[slotIndex].Enemy;
                if (enemy != null && !enemy.IsPooled && enemy.gameObject.activeInHierarchy)
                {
                    destination[written++] = enemy;
                }
            }

            return written;
        }

        private static bool IsPriorityConfig(EnemyConfigSO enemyConfig)
        {
            return enemyConfig != null && (enemyConfig.IsPriority || enemyConfig.EnemyType == EnemyType.LordOfShadows);
        }

        private bool AcquireSlotInternal(
            PoolCategory category,
            Vector2 position,
            EnemyConfigSO configOverride,
            Material defaultMaterialOverride,
            bool isPriorityRequest,
            Vector2 cameraCenter,
            out PoolHandle handle,
            out GameObject instance,
            out int acquiredSlotIndex)
        {
            if (!isInitialized)
            {
                handle = PoolHandle.Invalid;
                instance = null;
                acquiredSlotIndex = -1;
                return false;
            }

            Queue<int> availableQueue = GetAvailableQueue(category);
            if (availableQueue == null)
            {
                handle = PoolHandle.Invalid;
                instance = null;
                acquiredSlotIndex = -1;
                return false;
            }

            bool effectivePriority = category == PoolCategory.Enemy &&
                (isPriorityRequest || IsPriorityConfig(configOverride));

            if (category == PoolCategory.Enemy)
            {
                if (!effectivePriority)
                {
                    int regularCap = config != null ? config.RegularEnemyCap : PoolConfigSO.DefaultMaxActiveEnemies - PoolConfigSO.DefaultEliteReservedSlots;
                    if (activeRegularEnemyCount >= regularCap || availableQueue.Count == 0)
                    {
                        handle = PoolHandle.Invalid;
                        instance = null;
                        acquiredSlotIndex = -1;
                        return false;
                    }
                }
                else if (availableQueue.Count == 0)
                {
                    int evictSlotIndex = FindEnemyEvictionCandidate(cameraCenter);
                    if (evictSlotIndex < 0)
                    {
                        handle = PoolHandle.Invalid;
                        instance = null;
                        acquiredSlotIndex = -1;
                        return false;
                    }

                    // Pool eviction must NEVER emit GameEventBus.OnEnemyKilled.
                    ReleaseSlotInternal(evictSlotIndex, removeFromActiveList: true);
                }
            }
            else if (category == PoolCategory.Projectile)
            {
                if (availableQueue.Count == 0)
                {
                    if (projectileFifoHead < 0)
                    {
                        handle = PoolHandle.Invalid;
                        instance = null;
                        acquiredSlotIndex = -1;
                        return false;
                    }

                    ReleaseSlotInternal(projectileFifoHead, removeFromActiveList: true);
                }
            }
            else if (category == PoolCategory.Vfx)
            {
                if (availableQueue.Count == 0)
                {
                    if (vfxFifoHead < 0)
                    {
                        handle = PoolHandle.Invalid;
                        instance = null;
                        acquiredSlotIndex = -1;
                        return false;
                    }

                    ReleaseSlotInternal(vfxFifoHead, removeFromActiveList: true);
                }
            }
            else if (availableQueue.Count == 0)
            {
                handle = PoolHandle.Invalid;
                instance = null;
                acquiredSlotIndex = -1;
                return false;
            }

            if (availableQueue.Count == 0)
            {
                handle = PoolHandle.Invalid;
                instance = null;
                acquiredSlotIndex = -1;
                return false;
            }

            int globalSlotIndex = availableQueue.Dequeue();
            ref PoolSlot slot = ref allSlots[globalSlotIndex];

            slot.GenerationId = slot.GenerationId == uint.MaxValue ? 1u : slot.GenerationId + 1u;
            slot.IsActive = true;
            slot.ActiveListIndex = activeSlotIndices.Count;
            activeSlotIndices.Add(globalSlotIndex);

            if (category == PoolCategory.Enemy)
            {
                slot.IsPriorityEnemy = effectivePriority;
                if (effectivePriority)
                {
                    activePriorityEnemyCount++;
                }
                else
                {
                    activeRegularEnemyCount++;
                }

                if (activeEnemySlotIndices != null)
                {
                    slot.CategoryActiveIndex = activeEnemySlotIndices.Count;
                    activeEnemySlotIndices.Add(globalSlotIndex);
                }

                if (slot.Enemy != null)
                {
                    if (configOverride != null)
                    {
                        slot.Enemy.ApplyConfig(configOverride);
                    }

                    if (defaultMaterialOverride != null)
                    {
                        slot.Enemy.SetDefaultMaterial(defaultMaterialOverride);
                    }
                }
            }
            else if (category == PoolCategory.Gem)
            {
                if (activeGemSlotIndices != null)
                {
                    slot.CategoryActiveIndex = activeGemSlotIndices.Count;
                    activeGemSlotIndices.Add(globalSlotIndex);
                }
            }
            else if (category == PoolCategory.Projectile)
            {
                AppendFifoTail(globalSlotIndex, ref projectileFifoHead, ref projectileFifoTail);
            }
            else if (category == PoolCategory.Vfx)
            {
                AppendFifoTail(globalSlotIndex, ref vfxFifoHead, ref vfxFifoTail);
            }

            if (IsPoolableAlive(slot.Poolable))
            {
                slot.Poolable.OnAcquire();
            }

            if (slot.Instance != null)
            {
                Transform slotTransform = slot.Instance.transform;
                slotTransform.SetPositionAndRotation(new Vector3(position.x, position.y, 0f), Quaternion.identity);
                slotTransform.localScale = Vector3.one;
                slot.Instance.SetActive(true);

                if (slot.Enemy != null && slot.Enemy.Rb2D != null)
                {
                    slot.Enemy.Rb2D.linearVelocity = Vector2.zero;
                    slot.Enemy.Rb2D.angularVelocity = 0f;
                }
            }

            handle = new PoolHandle(slot.Id, slot.GenerationId);
            instance = slot.Instance;
            acquiredSlotIndex = globalSlotIndex;
            return true;
        }

        private void ReleaseSlotInternal(int globalSlotIndex, bool removeFromActiveList)
        {
            ref PoolSlot slot = ref allSlots[globalSlotIndex];
            slot.IsActive = false;

            if (slot.Category == PoolCategory.Enemy)
            {
                if (slot.IsPriorityEnemy)
                {
                    if (activePriorityEnemyCount > 0)
                    {
                        activePriorityEnemyCount--;
                    }
                }
                else
                {
                    if (activeRegularEnemyCount > 0)
                    {
                        activeRegularEnemyCount--;
                    }
                }

                slot.IsPriorityEnemy = false;
            }

            if (removeFromActiveList)
            {
                int removeIndex = slot.ActiveListIndex;
                int lastIndex = activeSlotIndices.Count - 1;
                if (removeIndex >= 0 && removeIndex <= lastIndex)
                {
                    if (removeIndex != lastIndex)
                    {
                        int movedSlotIndex = activeSlotIndices[lastIndex];
                        activeSlotIndices[removeIndex] = movedSlotIndex;
                        allSlots[movedSlotIndex].ActiveListIndex = removeIndex;
                    }

                    activeSlotIndices.RemoveAt(lastIndex);
                }

                slot.ActiveListIndex = -1;

                if (slot.Category == PoolCategory.Enemy)
                {
                    RemoveFromCategoryActiveList(globalSlotIndex, activeEnemySlotIndices);
                }
                else if (slot.Category == PoolCategory.Gem)
                {
                    RemoveFromCategoryActiveList(globalSlotIndex, activeGemSlotIndices);
                }
                else if (slot.Category == PoolCategory.Projectile)
                {
                    RemoveFromFifoList(globalSlotIndex, ref projectileFifoHead, ref projectileFifoTail);
                }
                else if (slot.Category == PoolCategory.Vfx)
                {
                    RemoveFromFifoList(globalSlotIndex, ref vfxFifoHead, ref vfxFifoTail);
                }
            }
            else
            {
                slot.CategoryActiveIndex = -1;
                slot.PrevFifoSlot = -1;
                slot.NextFifoSlot = -1;
            }

            if (slot.Instance != null)
            {
                if (IsPoolableAlive(slot.Poolable))
                {
                    slot.Poolable.OnRelease();
                }

                slot.Instance.SetActive(false);
            }

            Queue<int> queue = GetAvailableQueue(slot.Category);
            queue?.Enqueue(globalSlotIndex);
        }

        private int FindEnemyEvictionCandidate(Vector2 cameraCenter)
        {
            if (activeEnemySlotIndices == null || activeEnemySlotIndices.Count == 0)
            {
                return -1;
            }

            int bestRegularSlotIndex = -1;
            float bestRegularDistSqr = -1f;
            int bestEliteSlotIndex = -1;
            float bestEliteDistSqr = -1f;

            for (int i = 0; i < activeEnemySlotIndices.Count; i++)
            {
                int slotIndex = activeEnemySlotIndices[i];
                ref PoolSlot candidate = ref allSlots[slotIndex];
                if (!candidate.IsActive || candidate.Instance == null)
                {
                    continue;
                }

                if (candidate.Enemy != null && candidate.Enemy.EnemyType == EnemyType.LordOfShadows)
                {
                    continue;
                }

                Vector3 pos3 = candidate.Instance.transform.position;
                float dx = pos3.x - cameraCenter.x;
                float dy = pos3.y - cameraCenter.y;
                float distSqr = dx * dx + dy * dy;

                if (!candidate.IsPriorityEnemy)
                {
                    if (distSqr > bestRegularDistSqr)
                    {
                        bestRegularDistSqr = distSqr;
                        bestRegularSlotIndex = slotIndex;
                    }
                }
                else if (distSqr > bestEliteDistSqr)
                {
                    bestEliteDistSqr = distSqr;
                    bestEliteSlotIndex = slotIndex;
                }
            }

            return bestRegularSlotIndex >= 0 ? bestRegularSlotIndex : bestEliteSlotIndex;
        }

        private int FindNearestNonFullGemSlot(Vector2 position, int gemCap)
        {
            if (activeGemSlotIndices == null || activeGemSlotIndices.Count == 0)
            {
                return -1;
            }

            int bestSlotIndex = -1;
            float bestDistSqr = float.MaxValue;

            for (int i = 0; i < activeGemSlotIndices.Count; i++)
            {
                int slotIndex = activeGemSlotIndices[i];
                ref PoolSlot candidate = ref allSlots[slotIndex];
                if (!candidate.IsActive || candidate.Instance == null || candidate.Gem == null || candidate.Gem.XpAmount >= gemCap)
                {
                    continue;
                }

                Vector3 pos3 = candidate.Instance.transform.position;
                float dx = pos3.x - position.x;
                float dy = pos3.y - position.y;
                float distSqr = dx * dx + dy * dy;

                if (distSqr < bestDistSqr)
                {
                    bestDistSqr = distSqr;
                    bestSlotIndex = slotIndex;
                }
            }

            return bestSlotIndex;
        }

        private void RemoveFromCategoryActiveList(int globalSlotIndex, List<int> categoryList)
        {
            if (categoryList == null)
            {
                return;
            }

            ref PoolSlot slot = ref allSlots[globalSlotIndex];
            int removeIndex = slot.CategoryActiveIndex;
            int lastIndex = categoryList.Count - 1;
            if (removeIndex >= 0 && removeIndex <= lastIndex)
            {
                if (removeIndex != lastIndex)
                {
                    int movedSlotIndex = categoryList[lastIndex];
                    categoryList[removeIndex] = movedSlotIndex;
                    allSlots[movedSlotIndex].CategoryActiveIndex = removeIndex;
                }

                categoryList.RemoveAt(lastIndex);
            }

            slot.CategoryActiveIndex = -1;
        }

        private void AppendFifoTail(int slotIndex, ref int head, ref int tail)
        {
            ref PoolSlot slot = ref allSlots[slotIndex];
            slot.PrevFifoSlot = tail;
            slot.NextFifoSlot = -1;

            if (tail >= 0)
            {
                allSlots[tail].NextFifoSlot = slotIndex;
            }
            else
            {
                head = slotIndex;
            }

            tail = slotIndex;
        }

        private void RemoveFromFifoList(int slotIndex, ref int head, ref int tail)
        {
            ref PoolSlot slot = ref allSlots[slotIndex];
            int prev = slot.PrevFifoSlot;
            int next = slot.NextFifoSlot;

            if (prev >= 0)
            {
                allSlots[prev].NextFifoSlot = next;
            }
            else if (head == slotIndex)
            {
                head = next;
            }

            if (next >= 0)
            {
                allSlots[next].PrevFifoSlot = prev;
            }
            else if (tail == slotIndex)
            {
                tail = prev;
            }

            slot.PrevFifoSlot = -1;
            slot.NextFifoSlot = -1;
        }

        private static bool IsPoolableAlive(IPoolable poolable)
        {
            if (poolable == null)
            {
                return false;
            }

            return !(poolable is UnityEngine.Object unityObject) || unityObject != null;
        }

        private Queue<int> GetAvailableQueue(PoolCategory category)
        {
            switch (category)
            {
                case PoolCategory.Enemy:
                    return availableEnemies;
                case PoolCategory.Projectile:
                    return availableProjectiles;
                case PoolCategory.Gem:
                    return availableGems;
                case PoolCategory.Vfx:
                    return availableVfx;
                default:
                    return null;
            }
        }

        private GameObject[] GetBackingArray(PoolCategory category)
        {
            switch (category)
            {
                case PoolCategory.Enemy:
                    return enemyInstances;
                case PoolCategory.Projectile:
                    return projectileInstances;
                case PoolCategory.Gem:
                    return gemInstances;
                case PoolCategory.Vfx:
                    return vfxInstances;
                default:
                    return null;
            }
        }

        private void EnsureCategoryContainers()
        {
            enemyParent = EnsureContainer(enemyParent, "Enemies");
            projectileParent = EnsureContainer(projectileParent, "Projectiles");
            gemParent = EnsureContainer(gemParent, "Gems");
            vfxParent = EnsureContainer(vfxParent, "Vfx");
        }

        private Transform EnsureContainer(Transform existing, string containerName)
        {
            if (existing != null)
            {
                return existing;
            }

            var container = new GameObject(containerName);
            Transform containerTransform = container.transform;
            containerTransform.SetParent(transform, false);
            return containerTransform;
        }

        private void ValidateGemPrefabConfiguration()
        {
            if (gemPrefab == null)
            {
                return;
            }

            if (gemPrefab.GetComponentInChildren<Rigidbody2D>(true) != null ||
                gemPrefab.GetComponentInChildren<Collider2D>(true) != null)
            {
                Debug.LogError(
                    "[ObjectPoolService] Configured gemPrefab violates ADR-0001/ADR-0002: " +
                    "XP Soul Gems must have 0 Rigidbody2D and 0 Collider2D components.");
            }

            Component[] components = gemPrefab.GetComponentsInChildren<Component>(true);
            for (int i = 0; i < components.Length; i++)
            {
                if (components[i] != null && components[i].GetType().Name == "Light2D")
                {
                    Debug.LogError(
                        "[ObjectPoolService] Configured gemPrefab violates ADR-0004: " +
                        "XP Soul Gems must have 0 Light2D components.");
                    break;
                }
            }
        }

        private GameObject[] PrewarmCategory(
            PoolCategory category,
            GameObject prefab,
            Transform parent,
            string fallbackPrefix,
            int count,
            ref int nextGlobalIndex,
            out Queue<int> availableQueue)
        {
            var instances = new GameObject[count];
            availableQueue = new Queue<int>(count);

            // Suppress Awake/OnEnable on instantiated prefabs until SetActive(false) completes.
            bool wasParentActive = false;
            if (prefab != null && parent != null)
            {
                wasParentActive = parent.gameObject.activeSelf;
                parent.gameObject.SetActive(false);
            }

            try
            {
                for (int i = 0; i < count; i++)
                {
                    GameObject instance;
                    if (prefab != null)
                    {
                        instance = Instantiate(prefab, parent, false);
                    }
                    else
                    {
                        instance = new GameObject($"{fallbackPrefix}_{i:D3}");
                        instance.transform.SetParent(parent, false);

                        if (category == PoolCategory.Enemy)
                        {
                            SetupFallbackEnemyComponents(instance);
                        }
                        else if (category == PoolCategory.Projectile)
                        {
                            SetupFallbackProjectileComponents(instance);
                        }
                        else if (category == PoolCategory.Gem)
                        {
                            SetupFallbackGemComponents(instance);
                        }
                        else if (category == PoolCategory.Vfx)
                        {
                            SetupFallbackVfxComponents(instance);
                        }
                    }

                    PooledEnemy enemyComponent = category == PoolCategory.Enemy ? instance.GetComponent<PooledEnemy>() : null;
                    PooledProjectile projectileComponent = category == PoolCategory.Projectile ? instance.GetComponent<PooledProjectile>() : null;
                    PooledXpGem gemComponent = category == PoolCategory.Gem ? instance.GetComponent<PooledXpGem>() : null;
                    PooledVfx vfxComponent = category == PoolCategory.Vfx ? instance.GetComponent<PooledVfx>() : null;

                    if (category == PoolCategory.Projectile && projectileComponent == null)
                    {
                        projectileComponent = instance.AddComponent<PooledProjectile>();
                        projectileComponent.CacheComponents();
                    }
                    else if (category == PoolCategory.Gem && gemComponent == null)
                    {
                        gemComponent = instance.AddComponent<PooledXpGem>();
                        gemComponent.CacheComponents();
                    }
                    else if (category == PoolCategory.Vfx && vfxComponent == null)
                    {
                        vfxComponent = instance.AddComponent<PooledVfx>();
                        vfxComponent.CacheComponents();
                    }

                    IPoolable poolable = (IPoolable)enemyComponent
                        ?? (IPoolable)projectileComponent
                        ?? (IPoolable)gemComponent
                        ?? (IPoolable)vfxComponent
                        ?? instance.GetComponent<IPoolable>();

                    if (poolable != null)
                    {
                        poolable.OnRelease();
                    }

                    instance.SetActive(false);

                    EntityId entityId = instance.GetEntityId();
                    int globalIndex = nextGlobalIndex++;

                    allSlots[globalIndex] = new PoolSlot
                    {
                        Id = entityId,
                        Instance = instance,
                        Poolable = poolable,
                        Enemy = enemyComponent,
                        Projectile = projectileComponent,
                        Gem = gemComponent,
                        Vfx = vfxComponent,
                        Category = category,
                        GenerationId = 0u,
                        IsActive = false,
                        IsPriorityEnemy = false,
                        ActiveListIndex = -1,
                        CategoryActiveIndex = -1,
                        PrevFifoSlot = -1,
                        NextFifoSlot = -1
                    };

                    slotIndexByEntityId[entityId] = globalIndex;
                    instances[i] = instance;
                    availableQueue.Enqueue(globalIndex);
                }
            }
            finally
            {
                if (prefab != null && parent != null)
                {
                    parent.gameObject.SetActive(wasParentActive);
                }
            }

            return instances;
        }

        private static void SetupFallbackEnemyComponents(GameObject instance)
        {
            instance.AddComponent<SpriteRenderer>();

            var collider = instance.AddComponent<CircleCollider2D>();
            collider.isTrigger = true;
            collider.enabled = false;

            var rb2D = instance.AddComponent<Rigidbody2D>();
            rb2D.bodyType = RigidbodyType2D.Kinematic;
            rb2D.useFullKinematicContacts = true;
            rb2D.gravityScale = 0f;
            rb2D.constraints = RigidbodyConstraints2D.FreezeRotation;
            rb2D.linearVelocity = Vector2.zero;

            var enemy = instance.AddComponent<PooledEnemy>();
            enemy.CacheComponents();
        }

        private static void SetupFallbackProjectileComponents(GameObject instance)
        {
            int projectileLayer = LayerMask.NameToLayer("Projectile");
            if (projectileLayer >= 0)
            {
                instance.layer = projectileLayer;
            }

            instance.AddComponent<SpriteRenderer>();

            var collider = instance.AddComponent<CircleCollider2D>();
            collider.isTrigger = true;
            collider.enabled = false;

            var projectile = instance.AddComponent<PooledProjectile>();
            projectile.CacheComponents();
        }

        private static void SetupFallbackGemComponents(GameObject instance)
        {
            // ADR-0001/ADR-0002/ADR-0004: XP Soul Gems must carry 0 Rigidbody2D, 0 Collider2D, and 0 Light2D.
            instance.AddComponent<SpriteRenderer>();

            var gem = instance.AddComponent<PooledXpGem>();
            gem.CacheComponents();
        }

        private static void SetupFallbackVfxComponents(GameObject instance)
        {
            instance.AddComponent<SpriteRenderer>();

            var vfx = instance.AddComponent<PooledVfx>();
            vfx.CacheComponents();
        }

        private static void DestroyRuntimeConfig(PoolConfigSO runtimeConfig)
        {
            if (Application.isPlaying)
            {
                Destroy(runtimeConfig);
            }
            else
            {
                DestroyImmediate(runtimeConfig);
            }
        }
    }
}
