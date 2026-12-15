using System;
using System.Collections.Generic;
using LastSpark.Core.Lifecycle;
using LastSpark.Core.Simulation;
using LastSpark.Foundation.Events;
using LastSpark.Foundation.Pooling;
using UnityEngine;

namespace LastSpark.Core.Health
{
    /// <summary>
    /// Implements the ordered player damage intake pipeline (<c>TR-health-001</c>, <c>ADR-0006</c>):
    /// pre-mitigation <c>&lt; 30%</c> HP Surge save via <see cref="GameEventBus.OnIncomingHitWhileLowHp"/>,
    /// flat armor reduction (<c>min 1</c> floor), Anti-One-Shot caps (<c>25%</c> normal/Elite, <c>40%</c> telegraphed Boss),
    /// shield-before-HP absorption, <c>0.45s</c> i-frames, non-truncating post-draft grace, and
    /// <see cref="GameEventBus.OnLowHpThresholdReached"/> / <see cref="GameEventBus.OnPlayerDied"/> emission.
    /// </summary>
    /// <remarks>
    /// Zero mutable static fields are stored so Unity 6.6 skipped Domain Reload sessions remain isolated.
    /// Implements <see cref="IRunLifecycleResettable"/> for centralized <see cref="RunLifecycleController.ResetRun"/> teardown.
    /// </remarks>
    /// <example>
    /// <code>
    /// var host = new GameObject("HealthService");
    /// var health = host.AddComponent&lt;HealthDamageService&gt;();
    /// health.Configure(maxHp: 100, initialHp: 32);
    /// health.ApplyPlayerHit(90, isTelegraphedBossHit: false); // Caps to 25 -> CurrentHp == 7
    /// </code>
    /// </example>
    [DisallowMultipleComponent]
    public sealed class HealthDamageService : MonoBehaviour, IHealthDamageService, IRunLifecycleResettable, ICombatTickable
    {
        /// <summary>Default starting maximum HP for a new run (<c>100</c>).</summary>
        public const int DefaultBasePlayerHp = 100;

        /// <summary>Minimum allowed clamped <c>player_max_hp</c> (<c>80</c>).</summary>
        public const int MinPlayerMaxHp = 80;

        /// <summary>Maximum allowed clamped <c>player_max_hp</c> (<c>370</c>).</summary>
        public const int MaxPlayerMaxHp = 370;

        /// <summary>Fixed pre-allocated tracking capacity for active hit-flashing enemies (<c>128</c>).</summary>
        public const int MaxTrackedFlashingEnemies = 128;

        /// <summary>Fixed pre-allocated tracking capacity for active pooled damage text VFX (<c>64</c>).</summary>
        public const int MaxTrackedVfxEntries = 64;

        /// <summary>Default post-hit invulnerability frame duration in seconds (<c>0.45s</c>).</summary>
        public const float DefaultIFrameDuration = 0.45f;

        /// <summary>Default Last-Breath Surge invulnerability shield duration in seconds (<c>1.5s</c>).</summary>
        public const float DefaultSurgeShieldDuration = 1.5f;

        /// <summary>Default post-draft resume grace duration in seconds (<c>0.25s</c>).</summary>
        public const float DefaultPostDraftGraceDuration = 0.25f;

        /// <summary>Low-HP threshold ratio (<c>30%</c> MaxHP) triggering Surge warning and comeback window.</summary>
        public const float LowHpThresholdRatio = 0.30f;

        /// <summary>Integer percentage equivalent of <see cref="LowHpThresholdRatio"/> for exact threshold math.</summary>
        private const int LowHpThresholdPercent = 30;

        /// <summary>Maximum single-hit fraction of <c>MaxHp</c> allowed for standard/Elite hits (<c>25%</c>).</summary>
        public const float SingleHitCapRatio = 0.25f;

        /// <summary>Maximum single-hit fraction of <c>MaxHp</c> allowed for telegraphed Boss <c>[!]</c> hits (<c>40%</c>).</summary>
        public const float BossTelegraphCapRatio = 0.40f;

        /// <summary>Minimum damage floor applied whenever a non-invulnerable hit connects.</summary>
        public const int MinDamageFloor = 1;

        /// <summary>Upper bound for flat armor mitigation.</summary>
        public const int MaxFlatArmor = 20;

        /// <summary>Maximum allowed simulation timestep step in seconds (<c>0.05s</c>).</summary>
        public const float MaxDeltaTime = 0.05f;

        /// <summary>Fixed capacity of the non-allocating <see cref="Physics2D.OverlapCircle(Vector2, float, ContactFilter2D, Collider2D[])"/> scratch buffer (<c>128</c>).</summary>
        public const int OverlapBufferSize = 128;

        /// <summary>Default player contact overlap radius in world units (<c>0.45u</c>).</summary>
        public const float DefaultContactRadius = 0.45f;

        /// <summary>Physics2D layer name queried for enemy contact detection.</summary>
        public const string EnemyLayerName = "Enemy";

        [Header("Player Survivability Tuning")]
        [SerializeField]
        private int basePlayerHp = DefaultBasePlayerHp;

        [SerializeField]
        private float iFrameDuration = DefaultIFrameDuration;

        [SerializeField]
        private float surgeShieldDuration = DefaultSurgeShieldDuration;

        [SerializeField]
        private float postDraftGraceDuration = DefaultPostDraftGraceDuration;

        [SerializeField]
        private float singleHitCapRatio = SingleHitCapRatio;

        [SerializeField]
        private float bossTelegraphCapRatio = BossTelegraphCapRatio;

        [Header("Combat Contact & Pooling")]
        [SerializeField]
        private Transform contactOrigin;

        [SerializeField]
        private CircleCollider2D playerTriggerCollider;

        [SerializeField]
        private float contactRadius = DefaultContactRadius;

        [SerializeField]
        private ObjectPoolService poolService;

        [Header("Hit-Flash & VFX Feedback")]
        [SerializeField]
        private Material hitFlashMaterial;

        private struct ActiveVfxEntry
        {
            public PoolHandle Handle;
            public PooledVfx Vfx;
        }

        private readonly Collider2D[] overlapBuffer = new Collider2D[OverlapBufferSize];
        private readonly Dictionary<EntityId, PooledEnemy> enemyByEntityId = new Dictionary<EntityId, PooledEnemy>(OverlapBufferSize);
        private readonly PooledEnemy[] activeFlashingEnemies = new PooledEnemy[MaxTrackedFlashingEnemies];
        private readonly ActiveVfxEntry[] activeVfxEntries = new ActiveVfxEntry[MaxTrackedVfxEntries];
        private ObjectPoolService indexedPoolService;
        private ContactFilter2D enemyContactFilter;
        private bool contactFilterInitialized;
        private int activeFlashingEnemyCount;
        private int activeVfxCount;

        private int maxHp = DefaultBasePlayerHp;
        private int currentHp = DefaultBasePlayerHp;
        private int activeShield;
        private int flatArmor;
        private float invulnTimer;
        private float surgeShieldTimer;
        private bool adminGodMode;
        private bool isDead;
        private bool isInitialized;

        /// <inheritdoc />
        public int CurrentHp => currentHp;

        /// <inheritdoc />
        public int MaxHp => maxHp;

        /// <summary>Configured base player MaxHP before passive and meta multipliers.</summary>
        public int BasePlayerHp => basePlayerHp;

        /// <inheritdoc />
        public int ActiveShield => activeShield;

        /// <inheritdoc />
        public int FlatArmor => flatArmor;

        /// <inheritdoc />
        public float InvulnTimer => invulnTimer;

        /// <inheritdoc />
        public float SurgeShieldTimer => surgeShieldTimer;

        /// <inheritdoc />
        public bool IsInvulnerable => adminGodMode || invulnTimer > 0f || surgeShieldTimer > 0f;

        /// <summary>Whether Admin Tool God Mode invincibility is currently enabled.</summary>
        public bool IsAdminGodMode => adminGodMode;

        /// <inheritdoc />
        public bool IsLowHp => !isDead && currentHp > 0 && maxHp > 0 && (currentHp * 100L) < ((long)maxHp * LowHpThresholdPercent);

        /// <inheritdoc />
        public bool IsDead => isDead;

        /// <summary>Configured post-hit i-frame duration in seconds.</summary>
        public float IFrameDuration => iFrameDuration;

        /// <summary>Configured default Surge shield duration in seconds.</summary>
        public float SurgeShieldDuration => surgeShieldDuration;

        /// <summary>Configured default post-draft grace duration in seconds.</summary>
        public float PostDraftGraceDuration => postDraftGraceDuration;

        /// <summary>Pre-allocated capacity of the <c>Physics2D.OverlapCircle</c> scratch array (<c>128</c>).</summary>
        public int OverlapBufferCapacity => overlapBuffer.Length;

        /// <summary>Configured world-space origin transform for player contact overlap checks.</summary>
        public Transform ContactOrigin => contactOrigin;

        /// <summary>Optional player trigger <see cref="CircleCollider2D"/> providing offset and fallback radius.</summary>
        public CircleCollider2D PlayerTriggerCollider => playerTriggerCollider;

        /// <summary>Configured overlap radius for player contact detection.</summary>
        public float ContactRadius => contactRadius;

        /// <summary>Configured <see cref="ObjectPoolService"/> used to resolve <see cref="EntityId"/> targets and release killed enemies.</summary>
        public ObjectPoolService PoolService => poolService;

        /// <summary>Configured shared URP 2D SRP-Batcher hit-flash material applied on enemy hits.</summary>
        public Material HitFlashMaterial => hitFlashMaterial;

        /// <summary>Number of enemies currently tracked for timed hit-flash restoration.</summary>
        public int ActiveFlashingEnemyCount => activeFlashingEnemyCount;

        /// <summary>Number of pooled damage text VFX instances currently tracked for lifetime expiry.</summary>
        public int ActiveTrackedVfxCount => activeVfxCount;

        /// <summary>Number of colliders returned by the most recent <see cref="ProcessContacts"/> query.</summary>
        public int LastOverlapHitCount { get; private set; }

        private void Awake()
        {
            InitializeIfNeeded();
            EnsureContactFilterInitialized();
        }

        private void OnDestroy()
        {
            Array.Clear(overlapBuffer, 0, overlapBuffer.Length);
            ClearTrackedFeedbackState(restoreEnemyMaterial: false);
            enemyByEntityId.Clear();
            indexedPoolService = null;
            contactFilterInitialized = false;
        }

        /// <summary>
        /// Programmatically initializes or overrides runtime health state for tests and run bootstrappers
        /// without mutating serialized <see cref="ScriptableObject"/> assets.
        /// </summary>
        /// <param name="targetMaxHp">Initial maximum HP (clamped to <c>[80, 370]</c>).</param>
        /// <param name="initialHp">Starting HP, or <c>-1</c> to start at full <paramref name="targetMaxHp"/>.</param>
        /// <param name="targetFlatArmor">Initial flat armor clamped to <c>[0, 20]</c>.</param>
        /// <param name="initialShield">Initial absorption shield clamped to <c>&gt;= 0</c>.</param>
        /// <param name="targetIFrameDuration">Post-hit i-frame duration in seconds.</param>
        /// <param name="targetSurgeShieldDuration">Default Surge shield duration in seconds.</param>
        /// <param name="targetPostDraftGraceDuration">Default post-draft grace duration in seconds.</param>
        public void Configure(
            int targetMaxHp = DefaultBasePlayerHp,
            int initialHp = -1,
            int targetFlatArmor = 0,
            int initialShield = 0,
            float targetIFrameDuration = DefaultIFrameDuration,
            float targetSurgeShieldDuration = DefaultSurgeShieldDuration,
            float targetPostDraftGraceDuration = DefaultPostDraftGraceDuration)
        {
            basePlayerHp = ClampMaxHp(targetMaxHp);
            maxHp = basePlayerHp;
            currentHp = initialHp < 0 ? maxHp : Mathf.Clamp(initialHp, 0, maxHp);
            flatArmor = Mathf.Clamp(targetFlatArmor, 0, MaxFlatArmor);
            activeShield = Mathf.Max(0, initialShield);
            iFrameDuration = SanitizeDuration(targetIFrameDuration, DefaultIFrameDuration);
            surgeShieldDuration = SanitizeDuration(targetSurgeShieldDuration, DefaultSurgeShieldDuration);
            postDraftGraceDuration = SanitizeDuration(targetPostDraftGraceDuration, DefaultPostDraftGraceDuration);
            invulnTimer = 0f;
            surgeShieldTimer = 0f;
            adminGodMode = false;
            isDead = currentHp == 0;
            isInitialized = true;
        }

        /// <summary>
        /// Configures player contact detection dependencies, optional <see cref="ObjectPoolService"/>,
        /// and optional shared <c>M_SpriteHitFlash</c> material for <see cref="ProcessContacts"/> and
        /// <see cref="ApplyEnemyDamage(EntityId, float, float, float, float, Vector2)"/>
        /// without altering existing Story 3-1 <see cref="Configure"/> overloads.
        /// </summary>
        /// <param name="targetContactOrigin">Player origin transform used for <c>Physics2D.OverlapCircle</c>.</param>
        /// <param name="triggerCollider">Optional player trigger collider providing offset and fallback radius.</param>
        /// <param name="targetContactRadius">Overlap query radius in world units (default <c>0.45f</c>).</param>
        /// <param name="targetPoolService">Optional <see cref="ObjectPoolService"/> for <see cref="EntityId"/> lookups and enemy release.</param>
        /// <param name="targetHitFlashMaterial">Optional shared SRP-Batcher hit-flash material (<c>M_SpriteHitFlash</c>).</param>
        public void ConfigureCombat(
            Transform targetContactOrigin,
            CircleCollider2D triggerCollider = null,
            float targetContactRadius = DefaultContactRadius,
            ObjectPoolService targetPoolService = null,
            Material targetHitFlashMaterial = null)
        {
            contactOrigin = targetContactOrigin;
            playerTriggerCollider = triggerCollider;
            contactRadius = !float.IsNaN(targetContactRadius) && !float.IsInfinity(targetContactRadius) && targetContactRadius > 0f
                ? targetContactRadius
                : (triggerCollider != null && triggerCollider.radius > 0f ? triggerCollider.radius : DefaultContactRadius);

            if (targetHitFlashMaterial != null)
            {
                hitFlashMaterial = targetHitFlashMaterial;
            }

            if (!ReferenceEquals(poolService, targetPoolService))
            {
                poolService = targetPoolService;
                indexedPoolService = null;
                enemyByEntityId.Clear();
            }

            EnsureContactFilterInitialized();
            EnsureEnemyLookupIndex();
        }

        /// <inheritdoc />
        public void SetHitFlashMaterial(Material material)
        {
            hitFlashMaterial = material;
        }

        /// <inheritdoc />
        public void TickCombat(float dt)
        {
            float clampedDt = ClampDeltaTime(dt);
            TickTimers(clampedDt);
            TickFlashingEnemies(clampedDt);
            TickActiveVfx(clampedDt);
            ProcessContacts();
        }

        /// <inheritdoc />
        public bool ProcessContacts()
        {
            InitializeIfNeeded();
            EnsureContactFilterInitialized();

            if (isDead || IsInvulnerable)
            {
                LastOverlapHitCount = 0;
                return false;
            }

            Vector2 origin = ResolveContactOrigin();
            float radius = ResolveContactRadius();
            int hitCount = Physics2D.OverlapCircle(origin, radius, enemyContactFilter, overlapBuffer);
            int clampedCount = Mathf.Min(hitCount, overlapBuffer.Length);
            LastOverlapHitCount = clampedCount;

            for (int i = 0; i < clampedCount; i++)
            {
                Collider2D hitCollider = overlapBuffer[i];
                if (hitCollider == null)
                {
                    continue;
                }

                if (!hitCollider.TryGetComponent(out PooledEnemy enemy))
                {
                    enemy = hitCollider.GetComponentInParent<PooledEnemy>();
                }

                if (enemy == null || enemy.IsDead || enemy.IsPooled)
                {
                    continue;
                }

                bool applied = ApplyPlayerHit(enemy.ContactDamage, isTelegraphedBossHit: enemy.IsTelegraphedBossContact);
                if (applied || IsInvulnerable || isDead)
                {
                    return applied;
                }
            }

            return false;
        }

        /// <inheritdoc />
        public DamageResult ApplyEnemyDamage(
            PooledEnemy target,
            float weaponBaseDamage,
            float playerDamageBonus = 0f,
            float surgeDamageBonus = 0f,
            float critMultiplier = 1f,
            Vector2 knockbackImpulse = default)
        {
            if (target == null || target.IsDead || target.IsPooled || target.IsInvulnerable)
            {
                return DamageResult.Zero;
            }

            if (!IsFinite(weaponBaseDamage) || weaponBaseDamage <= 0f)
            {
                return DamageResult.Zero;
            }

            float safePlayerBonus = IsFinite(playerDamageBonus) ? playerDamageBonus : 0f;
            float safeSurgeBonus = IsFinite(surgeDamageBonus) ? surgeDamageBonus : 0f;
            float safeCrit = IsFinite(critMultiplier) ? Mathf.Max(0f, critMultiplier) : 1f;
            float totalDamageMultiplier = Mathf.Max(0f, 1f + safePlayerBonus + safeSurgeBonus);

            int computedDamage = Mathf.Max(
                MinDamageFloor,
                Mathf.RoundToInt(weaponBaseDamage * totalDamageMultiplier * safeCrit));

            float appliedHpDamage = target.TakeDamage(computedDamage);
            if (appliedHpDamage <= 0f)
            {
                return DamageResult.Zero;
            }

            target.ApplyKnockback(knockbackImpulse);

            bool killed = target.IsDead;
            Vector2 hitPosition = target.transform.position;

            if (hitFlashMaterial != null)
            {
                target.TriggerHitFlash(hitFlashMaterial, PooledEnemy.DefaultHitFlashDuration);
                if (!killed)
                {
                    TrackFlashingEnemy(target);
                }
            }

            SpawnDamageTextVfx(hitPosition, computedDamage);

            if (killed)
            {
                UntrackFlashingEnemy(target);
                GameEventBus.RaiseEnemyKilled(
                    new EnemyKilledEvent(target.EnemyType, hitPosition, target.XpValue));

                if (poolService != null &&
                    poolService.IsInitialized &&
                    poolService.TryGetHandle(target.gameObject, out PoolHandle handle))
                {
                    poolService.Release(handle);
                }
            }

            return new DamageResult(computedDamage, killed);
        }

        /// <inheritdoc />
        public DamageResult ApplyEnemyDamage(
            EntityId targetId,
            float weaponBaseDamage,
            float playerDamageBonus = 0f,
            float surgeDamageBonus = 0f,
            float critMultiplier = 1f,
            Vector2 knockbackImpulse = default)
        {
            if (targetId == EntityId.None || poolService == null || !poolService.IsInitialized)
            {
                return DamageResult.Zero;
            }

            EnsureEnemyLookupIndex();

            if (!enemyByEntityId.TryGetValue(targetId, out PooledEnemy target) || target == null)
            {
                return DamageResult.Zero;
            }

            return ApplyEnemyDamage(
                target,
                weaponBaseDamage,
                playerDamageBonus,
                surgeDamageBonus,
                critMultiplier,
                knockbackImpulse);
        }

        /// <inheritdoc />
        public bool ApplyPlayerHit(int incomingDamage, bool isTelegraphedBossHit = false)
        {
            return TakePlayerDamage(new PlayerDamagePacket(incomingDamage, isTelegraphedBossHit));
        }

        /// <inheritdoc />
        public bool TakePlayerDamage(PlayerDamagePacket packet)
        {
            InitializeIfNeeded();

            // Step 1: Reject non-positive damage or hits after Defeat.
            if (packet.IncomingDamage <= 0 || isDead)
            {
                return false;
            }

            // Step 2: Check active i-frames or Surge invulnerability shield.
            if (IsInvulnerable)
            {
                return false;
            }

            // Step 3: Pre-mitigation < 30% HP Surge rescue opportunity.
            if (IsLowHp)
            {
                GameEventBus.RaiseIncomingHitWhileLowHp(
                    new IncomingHitWhileLowHpEvent(packet.IncomingDamage, currentHp, maxHp, packet.IsTelegraphedBossHit));

                if (IsInvulnerable || isDead)
                {
                    return false;
                }
            }

            // Step 4: Flat armor mitigation (min 1 floor) & Anti-One-Shot cap (25% normal/Elite, 40% telegraphed Boss).
            int clampedArmor = Mathf.Clamp(flatArmor, 0, MaxFlatArmor);
            int rawMitigated = Mathf.Max(MinDamageFloor, packet.IncomingDamage - clampedArmor);
            float capRatio = packet.IsTelegraphedBossHit ? bossTelegraphCapRatio : singleHitCapRatio;
            int maxHit = Mathf.Max(MinDamageFloor, Mathf.FloorToInt(maxHp * capRatio));
            int cappedHit = Mathf.Min(rawMitigated, maxHit);

            // Step 5: Shield absorption prior to HP deduction.
            int shieldAbsorbed = Mathf.Min(activeShield, cappedHit);
            if (shieldAbsorbed > 0)
            {
                activeShield -= shieldAbsorbed;
                GameEventBus.RaiseShieldChanged(new ShieldChangedEvent(activeShield > 0, activeShield));
            }

            int remainingHit = cappedHit - shieldAbsorbed;
            int hpDamage = Mathf.Min(currentHp, remainingHit);
            if (hpDamage > 0)
            {
                currentHp -= hpDamage;
                GameEventBus.RaiseHpChanged(new HpChangedEvent(currentHp, maxHp));
            }

            // Step 6: Trigger 0.45s i-frames and emit damage / low-HP / death events.
            invulnTimer = Mathf.Max(invulnTimer, iFrameDuration);
            GameEventBus.RaisePlayerDamaged(
                new PlayerDamagedEvent(hpDamage, shieldAbsorbed, currentHp, maxHp, packet.IsTelegraphedBossHit));

            if (currentHp == 0)
            {
                isDead = true;
                GameEventBus.RaisePlayerDied(currentHp, maxHp);
            }
            else if (IsLowHp)
            {
                GameEventBus.RaiseLowHpThresholdReached(new LowHpThresholdReachedEvent(currentHp, maxHp));
            }

            return hpDamage > 0 || shieldAbsorbed > 0;
        }

        /// <inheritdoc />
        public void ActivateSurgeShield(float duration = DefaultSurgeShieldDuration)
        {
            InitializeIfNeeded();

            if (isDead || float.IsNaN(duration) || float.IsInfinity(duration) || duration <= 0f)
            {
                return;
            }

            bool wasActive = surgeShieldTimer > 0f;
            surgeShieldTimer = Mathf.Max(surgeShieldTimer, duration);
            if (!wasActive)
            {
                GameEventBus.RaiseShieldChanged(new ShieldChangedEvent(activeShield > 0 || surgeShieldTimer > 0f, activeShield));
            }
        }

        /// <inheritdoc />
        public void ActivatePostDraftGrace(float duration = DefaultPostDraftGraceDuration)
        {
            InitializeIfNeeded();

            if (isDead || float.IsNaN(duration) || float.IsInfinity(duration) || duration <= 0f)
            {
                return;
            }

            invulnTimer = Mathf.Max(invulnTimer, duration);
        }

        /// <inheritdoc />
        public void TickTimers(float deltaTime)
        {
            InitializeIfNeeded();

            if (float.IsNaN(deltaTime) || float.IsInfinity(deltaTime) || deltaTime <= 0f)
            {
                return;
            }

            float clampedDelta = Mathf.Min(deltaTime, MaxDeltaTime);

            if (invulnTimer > 0f)
            {
                invulnTimer = Mathf.Max(0f, invulnTimer - clampedDelta);
            }

            if (surgeShieldTimer > 0f)
            {
                surgeShieldTimer = Mathf.Max(0f, surgeShieldTimer - clampedDelta);
                if (surgeShieldTimer <= 0f)
                {
                    GameEventBus.RaiseShieldChanged(new ShieldChangedEvent(activeShield > 0, activeShield));
                }
            }
        }

        /// <inheritdoc />
        public void SetActiveShield(int shieldAmount)
        {
            InitializeIfNeeded();

            int sanitized = Mathf.Max(0, shieldAmount);
            if (activeShield == sanitized)
            {
                return;
            }

            activeShield = sanitized;
            GameEventBus.RaiseShieldChanged(new ShieldChangedEvent(activeShield > 0 || surgeShieldTimer > 0f, activeShield));
        }

        /// <inheritdoc />
        public void SetFlatArmor(int targetFlatArmor)
        {
            InitializeIfNeeded();
            flatArmor = Mathf.Clamp(targetFlatArmor, 0, MaxFlatArmor);
        }

        /// <inheritdoc />
        public int RecalculateMaxHp(int baseHp, float passiveHpBonus, int metaHpBonus)
        {
            float safePassive = IsFinite(passiveHpBonus) ? Mathf.Max(0f, passiveHpBonus) : 0f;
            int computedMaxHp = ClampMaxHp(Mathf.RoundToInt(baseHp * (1f + safePassive) + metaHpBonus));
            return SetMaxHp(computedMaxHp, addPositiveDeltaToCurrent: true);
        }

        /// <inheritdoc />
        public int SetMaxHp(int newMaxHp, bool addPositiveDeltaToCurrent = true)
        {
            InitializeIfNeeded();

            int clampedMaxHp = ClampMaxHp(newMaxHp);
            int previousMaxHp = maxHp;
            int previousCurrentHp = currentHp;
            int delta = clampedMaxHp - previousMaxHp;

            maxHp = clampedMaxHp;
            if (!isDead && addPositiveDeltaToCurrent && delta > 0)
            {
                currentHp = Mathf.Min(maxHp, currentHp + delta);
            }
            else
            {
                currentHp = Mathf.Clamp(currentHp, 0, maxHp);
            }

            if (maxHp != previousMaxHp || currentHp != previousCurrentHp)
            {
                GameEventBus.RaiseHpChanged(new HpChangedEvent(currentHp, maxHp));
            }

            return maxHp;
        }

        /// <inheritdoc />
        public int ApplyHeal(int amount, bool allowAboveLowHpThreshold = true)
        {
            InitializeIfNeeded();

            if (isDead || currentHp <= 0 || amount <= 0)
            {
                return 0;
            }

            int ceiling = allowAboveLowHpThreshold
                ? maxHp
                : Mathf.Max(currentHp, Mathf.FloorToInt(maxHp * LowHpThresholdRatio));
            int missing = Mathf.Max(0, ceiling - currentHp);
            int actualHealed = Mathf.Min(amount, missing);

            if (actualHealed > 0)
            {
                currentHp += actualHealed;
                GameEventBus.RaiseHpChanged(new HpChangedEvent(currentHp, maxHp));
            }

            return actualHealed;
        }

        /// <summary>
        /// Enables or disables Admin Tool God Mode invincibility (ignores all player damage when enabled).
        /// </summary>
        public void SetAdminGodMode(bool enabled)
        {
            InitializeIfNeeded();
            adminGodMode = enabled;
        }

        /// <summary>
        /// Immediately restores player HP to full <see cref="MaxHp"/> for Admin Tool testing.
        /// </summary>
        /// <returns>Actual HP amount restored.</returns>
        public int HealFullAdmin()
        {
            InitializeIfNeeded();
            if (isDead || currentHp >= maxHp)
            {
                return 0;
            }

            return ApplyHeal(maxHp - currentHp, allowAboveLowHpThreshold: true);
        }

        /// <inheritdoc />
        public void OnRunReset()
        {
            ResetRun();
        }

        /// <inheritdoc />
        public void ResetRun()
        {
            ClearTrackedFeedbackState(restoreEnemyMaterial: true);
            basePlayerHp = ClampMaxHp(basePlayerHp);
            maxHp = basePlayerHp;
            currentHp = maxHp;
            activeShield = 0;
            flatArmor = 0;
            invulnTimer = 0f;
            surgeShieldTimer = 0f;
            adminGodMode = false;
            isDead = false;
            LastOverlapHitCount = 0;
            isInitialized = true;

            GameEventBus.RaiseHpChanged(new HpChangedEvent(currentHp, maxHp));
            GameEventBus.RaiseShieldChanged(new ShieldChangedEvent(false, 0));
        }

        private void InitializeIfNeeded()
        {
            if (isInitialized)
            {
                return;
            }

            basePlayerHp = ClampMaxHp(basePlayerHp);
            maxHp = basePlayerHp;
            currentHp = maxHp;
            activeShield = 0;
            flatArmor = Mathf.Clamp(flatArmor, 0, MaxFlatArmor);
            iFrameDuration = SanitizeDuration(iFrameDuration, DefaultIFrameDuration);
            surgeShieldDuration = SanitizeDuration(surgeShieldDuration, DefaultSurgeShieldDuration);
            postDraftGraceDuration = SanitizeDuration(postDraftGraceDuration, DefaultPostDraftGraceDuration);
            invulnTimer = 0f;
            surgeShieldTimer = 0f;
            adminGodMode = false;
            isDead = false;
            LastOverlapHitCount = 0;
            isInitialized = true;
        }

        private static int ClampMaxHp(int rawMaxHp)
        {
            return Mathf.Clamp(rawMaxHp, MinPlayerMaxHp, MaxPlayerMaxHp);
        }

        private static float ClampDeltaTime(float rawDeltaTime)
        {
            if (float.IsNaN(rawDeltaTime) || float.IsInfinity(rawDeltaTime) || rawDeltaTime <= 0f)
            {
                return 0f;
            }

            return Mathf.Min(rawDeltaTime, MaxDeltaTime);
        }

        private static float SanitizeDuration(float value, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f)
            {
                return fallback;
            }

            return value;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private void EnsureContactFilterInitialized()
        {
            if (contactFilterInitialized)
            {
                return;
            }

            int enemyLayer = LayerMask.NameToLayer(EnemyLayerName);
            enemyContactFilter = new ContactFilter2D
            {
                useTriggers = true,
                useLayerMask = enemyLayer >= 0,
                layerMask = enemyLayer >= 0 ? (1 << enemyLayer) : Physics2D.AllLayers
            };
            contactFilterInitialized = true;
        }

        private void EnsureEnemyLookupIndex()
        {
            if (poolService == null || !poolService.IsInitialized)
            {
                return;
            }

            if (ReferenceEquals(indexedPoolService, poolService) && enemyByEntityId.Count > 0)
            {
                return;
            }

            enemyByEntityId.Clear();
            int enemyCount = poolService.PrewarmedEnemyCount;
            for (int i = 0; i < enemyCount; i++)
            {
                GameObject instance = poolService.GetPooledInstanceAt(PoolCategory.Enemy, i);
                if (instance != null && instance.TryGetComponent(out PooledEnemy pooledEnemy))
                {
                    enemyByEntityId[instance.GetEntityId()] = pooledEnemy;
                }
            }

            indexedPoolService = poolService;
        }

        private Vector2 ResolveContactOrigin()
        {
            Vector2 baseOrigin;
            if (contactOrigin != null)
            {
                baseOrigin = contactOrigin.position;
            }
            else if (playerTriggerCollider != null)
            {
                baseOrigin = playerTriggerCollider.transform.position;
            }
            else
            {
                baseOrigin = transform.position;
            }

            if (playerTriggerCollider != null)
            {
                baseOrigin += playerTriggerCollider.offset;
            }

            return baseOrigin;
        }

        private float ResolveContactRadius()
        {
            if (IsFinite(contactRadius) && contactRadius > 0f)
            {
                return contactRadius;
            }

            if (playerTriggerCollider != null && playerTriggerCollider.radius > 0f)
            {
                return playerTriggerCollider.radius;
            }

            return DefaultContactRadius;
        }

        private void TrackFlashingEnemy(PooledEnemy target)
        {
            if (target == null)
            {
                return;
            }

            for (int i = 0; i < activeFlashingEnemyCount; i++)
            {
                if (ReferenceEquals(activeFlashingEnemies[i], target))
                {
                    return;
                }
            }

            if (activeFlashingEnemyCount < activeFlashingEnemies.Length)
            {
                activeFlashingEnemies[activeFlashingEnemyCount++] = target;
            }
        }

        private void UntrackFlashingEnemy(PooledEnemy target)
        {
            if (target == null || activeFlashingEnemyCount == 0)
            {
                return;
            }

            for (int i = activeFlashingEnemyCount - 1; i >= 0; i--)
            {
                if (ReferenceEquals(activeFlashingEnemies[i], target))
                {
                    int lastIndex = --activeFlashingEnemyCount;
                    activeFlashingEnemies[i] = activeFlashingEnemies[lastIndex];
                    activeFlashingEnemies[lastIndex] = null;
                    return;
                }
            }
        }

        private void TickFlashingEnemies(float clampedDt)
        {
            for (int i = activeFlashingEnemyCount - 1; i >= 0; i--)
            {
                PooledEnemy enemy = activeFlashingEnemies[i];
                if (enemy == null || enemy.IsPooled || enemy.IsDead)
                {
                    if (enemy != null && enemy.IsHitFlashActive)
                    {
                        enemy.SetHitFlash(false);
                    }

                    RemoveFlashingEnemyAt(i);
                    continue;
                }

                if (!enemy.TickHitFlash(clampedDt))
                {
                    RemoveFlashingEnemyAt(i);
                }
            }
        }

        private void RemoveFlashingEnemyAt(int index)
        {
            int lastIndex = --activeFlashingEnemyCount;
            activeFlashingEnemies[index] = activeFlashingEnemies[lastIndex];
            activeFlashingEnemies[lastIndex] = null;
        }

        private void SpawnDamageTextVfx(Vector2 worldPosition, int damageAmount)
        {
            if (poolService == null || !poolService.IsInitialized)
            {
                return;
            }

            if (!poolService.TryAcquireVfx(worldPosition, out PoolHandle vfxHandle, out PooledVfx vfx) || vfx == null)
            {
                return;
            }

            vfx.ConfigureDamagePopup(damageAmount, PooledVfx.DefaultDamageTextDuration);
            TrackActiveVfx(vfxHandle, vfx);
        }

        private void TrackActiveVfx(PoolHandle vfxHandle, PooledVfx vfx)
        {
            if (!vfxHandle.IsValid || vfx == null)
            {
                return;
            }

            for (int i = 0; i < activeVfxCount; i++)
            {
                if (ReferenceEquals(activeVfxEntries[i].Vfx, vfx) || activeVfxEntries[i].Handle.Id == vfxHandle.Id)
                {
                    activeVfxEntries[i] = new ActiveVfxEntry
                    {
                        Handle = vfxHandle,
                        Vfx = vfx
                    };
                    return;
                }
            }

            if (activeVfxCount < activeVfxEntries.Length)
            {
                activeVfxEntries[activeVfxCount++] = new ActiveVfxEntry
                {
                    Handle = vfxHandle,
                    Vfx = vfx
                };
            }
        }

        private void TickActiveVfx(float clampedDt)
        {
            for (int i = activeVfxCount - 1; i >= 0; i--)
            {
                ActiveVfxEntry entry = activeVfxEntries[i];
                if (entry.Vfx == null || entry.Vfx.IsPooled || (poolService != null && !poolService.IsHandleActive(entry.Handle)))
                {
                    RemoveActiveVfxAt(i);
                    continue;
                }

                if (entry.Vfx.StepLifetime(clampedDt))
                {
                    RemoveActiveVfxAt(i);
                    if (poolService != null && poolService.IsInitialized)
                    {
                        poolService.Release(entry.Handle);
                    }
                }
            }
        }

        private void RemoveActiveVfxAt(int index)
        {
            int lastIndex = --activeVfxCount;
            activeVfxEntries[index] = activeVfxEntries[lastIndex];
            activeVfxEntries[lastIndex] = default;
        }

        private void ClearTrackedFeedbackState(bool restoreEnemyMaterial)
        {
            for (int i = 0; i < activeFlashingEnemyCount; i++)
            {
                PooledEnemy enemy = activeFlashingEnemies[i];
                if (restoreEnemyMaterial && enemy != null && enemy.IsHitFlashActive)
                {
                    enemy.SetHitFlash(false);
                }

                activeFlashingEnemies[i] = null;
            }

            activeFlashingEnemyCount = 0;

            for (int i = 0; i < activeVfxCount; i++)
            {
                activeVfxEntries[i] = default;
            }

            activeVfxCount = 0;
        }
    }
}
