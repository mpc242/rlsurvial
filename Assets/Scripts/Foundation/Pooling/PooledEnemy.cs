using LastSpark.Foundation.Events;
using UnityEngine;

namespace LastSpark.Foundation.Pooling
{
    /// <summary>
    /// Unified pooled enemy component driven by <see cref="EnemyConfigSO"/> and implementing <see cref="IPoolable"/>.
    /// Enforces deterministic reset of transform, <see cref="Rigidbody2D.linearVelocity"/>, HP, combat flags,
    /// <see cref="SpriteRenderer"/> properties (sprite, white color, flipX, sharedMaterial), <see cref="Collider2D"/>,
    /// and optional <see cref="TrailRenderer"/> on both <see cref="OnAcquire"/> and <see cref="OnRelease"/>.
    /// </summary>
    /// <example>
    /// <code>
    /// PooledEnemy enemy = poolService.AcquireEnemy(new Vector2(6f, 0f), defaultEnemyMaterial);
    /// enemy.TakeDamage(enemy.MaxHp);
    /// if (poolService.TryGetHandle(enemy.gameObject, out PoolHandle handle))
    /// {
    ///     poolService.Release(handle);
    /// }
    /// </code>
    /// </example>
    public sealed class PooledEnemy : MonoBehaviour, IPoolable
    {
        /// <summary>Physics2D layer name assigned to acquired enemies when present in TagManager.</summary>
        public const string EnemyLayerName = "Enemy";

        /// <summary>Default SRP-Batcher hit-flash duration in seconds (<c>0.08s</c>).</summary>
        public const float DefaultHitFlashDuration = 0.08f;

        [Header("Default Tuning")]
        [SerializeField]
        private EnemyConfigSO defaultConfig;

        [SerializeField]
        private Material defaultMaterial;

        [SerializeField]
        private Sprite defaultSprite;

        [Header("Cached Components (Auto-Resolved if Unassigned)")]
        [SerializeField]
        private SpriteRenderer spriteRenderer;

        [SerializeField]
        private Collider2D enemyCollider;

        [SerializeField]
        private Rigidbody2D rb2D;

        [SerializeField]
        private TrailRenderer trailRenderer;

        [SerializeField]
        private SpriteRenderer eliteAuraRenderer;

        private const float DefaultRegularColliderRadius = 0.5f;
        private const float DefaultEliteColliderRadius = 0.65f;
        private const float DefaultBossColliderRadius = 0.90f;
        private const float HitBounceDuration = 0.12f;

        private static readonly Color BossPhase2SpriteTint = new Color(1.0f, 0.28f, 0.42f, 1.0f);
        private static readonly Color BossPhase2AuraTint = new Color(1.0f, 0.22f, 0.36f, 0.90f);

        private EnemyConfigSO activeConfig;
        private Material baselineMaterial;
        private Sprite baselineSprite;
        private Sprite activeAuraSprite;
        private Material activeAuraMaterial;
        private EnemyType enemyType = EnemyType.Bat;
        private float maxHp = EnemyConfigSO.DefaultMaxHp;
        private float currentHp = EnemyConfigSO.DefaultMaxHp;
        private float runtimeSpeedMultiplier = 1f;
        private float knockbackScaleOverride = -1f;
        private bool isBossPhase2Enraged;
        private bool isBossTransforming;
        private bool isDead;
        private bool isInvulnerable;
        private bool isHitFlashActive;
        private float hitFlashTimer;
        private float animClock;
        private float hitBounceTimer;
        private bool isTelegraphedBossContact;
        private bool hasScaledMaxHpOverride;
        private bool isPooled = true;
        private uint generationId;
        private bool componentsCached;

        /// <inheritdoc />
        public uint GenerationId => generationId;

        /// <inheritdoc />
        public bool IsPooled => isPooled;

        /// <summary>Active enemy archetype.</summary>
        public EnemyType EnemyType => enemyType;

        /// <summary>Active enemy configuration asset, if assigned.</summary>
        public EnemyConfigSO ActiveConfig => activeConfig;

        /// <summary>Maximum HP for the current checkout.</summary>
        public float MaxHp => maxHp;

        /// <summary>Current remaining HP.</summary>
        public float CurrentHp => currentHp;

        /// <summary>Whether this enemy has been marked dead during the current checkout.</summary>
        public bool IsDead => isDead;

        /// <summary>Steering speed in units/sec from the active config multiplied by runtime pacing/phase multiplier.</summary>
        public float MoveSpeed =>
            (activeConfig != null ? activeConfig.MoveSpeed : EnemyConfigSO.DefaultMoveSpeed) * runtimeSpeedMultiplier;

        /// <summary>Current per-checkout runtime movement speed multiplier.</summary>
        public float RuntimeSpeedMultiplier => runtimeSpeedMultiplier;

        /// <summary>Whether Boss Phase 2 enraged visual recolor is active.</summary>
        public bool IsBossPhase2Enraged => isBossPhase2Enraged;

        /// <summary>Whether Boss Phase 2 transformation animation pulse is currently playing.</summary>
        public bool IsBossTransforming => isBossTransforming;

        /// <summary>Whether this enemy holds an Elite or Boss priority archetype.</summary>
        public bool IsPriority => activeConfig != null
            ? (activeConfig.IsPriority || activeConfig.EnemyType == EnemyType.LordOfShadows)
            : (enemyType == EnemyType.ElitePumpkinLord || enemyType == EnemyType.LordOfShadows);

        /// <summary>Whether this enemy is currently invulnerable.</summary>
        public bool IsInvulnerable => isInvulnerable;

        /// <summary>Contact damage dealt to the player on body overlap (clamped &gt;= 1).</summary>
        public int ContactDamage
        {
            get
            {
                EnemyConfigSO cfg = activeConfig != null ? activeConfig : defaultConfig;
                int raw = cfg != null ? cfg.ContactDamage : EnemyConfigSO.DefaultContactDamage;
                return raw > 0 ? raw : EnemyConfigSO.DefaultContactDamage;
            }
        }

        /// <summary>XP Soul Gem value dropped when defeated in combat (clamped &gt;= 1).</summary>
        public int XpValue
        {
            get
            {
                EnemyConfigSO cfg = activeConfig != null ? activeConfig : defaultConfig;
                int raw = cfg != null ? cfg.XpValue : EnemyConfigSO.DefaultXpValue;
                return raw > 0 ? raw : EnemyConfigSO.DefaultXpValue;
            }
        }

        /// <summary>Whether contact with this enemy currently counts as a telegraphed Boss <c>[!]</c> strike (<c>false</c> by default).</summary>
        public bool IsTelegraphedBossContact => isTelegraphedBossContact;

        /// <summary>Whether the hit-flash material override is currently active.</summary>
        public bool IsHitFlashActive => isHitFlashActive;

        /// <summary>Remaining duration in seconds of the active SRP-Batcher hit-flash.</summary>
        public float HitFlashTimer => hitFlashTimer;

        /// <summary>Cached baseline material restored on acquire and release.</summary>
        public Material DefaultMaterial => defaultMaterial;

        /// <summary>Cached baseline sprite restored on acquire and release.</summary>
        public Sprite DefaultSprite => defaultSprite;

        /// <summary>Cached <see cref="SpriteRenderer"/> component, if present.</summary>
        public SpriteRenderer SpriteRenderer => spriteRenderer;

        /// <summary>Cached <see cref="Collider2D"/> component, if present.</summary>
        public Collider2D EnemyCollider => enemyCollider;

        /// <summary>Cached <see cref="Rigidbody2D"/> component, if present.</summary>
        public Rigidbody2D Rb2D => rb2D;

        /// <summary>Cached optional <see cref="TrailRenderer"/> component, if present.</summary>
        public TrailRenderer TrailRenderer => trailRenderer;

        /// <summary>Cached optional child aura <see cref="SpriteRenderer"/> for Elite priority enemies.</summary>
        public SpriteRenderer EliteAuraRenderer => eliteAuraRenderer;

        private void Awake()
        {
            CacheComponents();
        }

        /// <summary>
        /// Resolves and caches attached components and default visual state.
        /// Safe to call multiple times in EditMode or PlayMode before first activation.
        /// </summary>
        public void CacheComponents()
        {
            if (componentsCached)
            {
                return;
            }

            if (spriteRenderer == null)
            {
                spriteRenderer = GetComponent<SpriteRenderer>();
            }

            if (enemyCollider == null)
            {
                enemyCollider = GetComponent<Collider2D>();
            }

            if (rb2D == null)
            {
                rb2D = GetComponent<Rigidbody2D>();
            }

            if (trailRenderer == null)
            {
                trailRenderer = GetComponent<TrailRenderer>();
            }

            if (eliteAuraRenderer == null)
            {
                Transform auraChild = transform.Find("EliteAura");
                if (auraChild == null)
                {
                    var auraGo = new GameObject("EliteAura");
                    auraGo.transform.SetParent(transform, false);
                    auraGo.transform.localPosition = new Vector3(0f, -0.45f, 0f);
                    eliteAuraRenderer = auraGo.AddComponent<SpriteRenderer>();
                    eliteAuraRenderer.sortingOrder = spriteRenderer != null ? spriteRenderer.sortingOrder - 1 : 2;
                    eliteAuraRenderer.sharedMaterial = spriteRenderer != null ? spriteRenderer.sharedMaterial : defaultMaterial;
                    eliteAuraRenderer.enabled = false;
                }
                else if (!auraChild.TryGetComponent(out eliteAuraRenderer))
                {
                    eliteAuraRenderer = auraChild.gameObject.AddComponent<SpriteRenderer>();
                    eliteAuraRenderer.enabled = false;
                }
            }

            if (spriteRenderer != null)
            {
                if (defaultMaterial == null)
                {
                    defaultMaterial = spriteRenderer.sharedMaterial;
                }

                if (defaultSprite == null)
                {
                    defaultSprite = spriteRenderer.sprite;
                }
            }

            baselineMaterial = defaultMaterial;
            baselineSprite = defaultSprite;

            if (defaultConfig != null)
            {
                ApplyConfig(defaultConfig);
            }
            else
            {
                maxHp = Mathf.Max(1f, maxHp);
                currentHp = maxHp;
            }

            componentsCached = true;
        }

        /// <summary>
        /// Applies an immutable <see cref="EnemyConfigSO"/> to this enemy instance without mutating the asset.
        /// </summary>
        /// <param name="config">Configuration asset to apply, or <c>null</c> to revert to defaults.</param>
        public void ApplyConfig(EnemyConfigSO config)
        {
            CacheComponents();
            activeConfig = config;

            if (config != null)
            {
                enemyType = config.EnemyType;
                maxHp = Mathf.Max(1f, config.MaxHp);
                defaultSprite = config.DefaultSprite != null ? config.DefaultSprite : baselineSprite;
                defaultMaterial = config.DefaultMaterial != null ? config.DefaultMaterial : baselineMaterial;
                activeAuraSprite = config.AuraSprite;
                activeAuraMaterial = config.AuraMaterial;
            }
            else
            {
                enemyType = EnemyType.Bat;
                maxHp = EnemyConfigSO.DefaultMaxHp;
                defaultSprite = baselineSprite;
                defaultMaterial = baselineMaterial;
                activeAuraSprite = null;
                activeAuraMaterial = null;
            }

            hasScaledMaxHpOverride = false;
            currentHp = maxHp;
            SyncColliderRadius();
            SyncAuraRenderer(enableComponents: !isPooled);
        }

        /// <summary>
        /// Updates the baseline <see cref="DefaultMaterial"/> restored on <see cref="OnAcquire"/> and <see cref="OnRelease"/>.
        /// </summary>
        /// <param name="material">Baseline SRP-Batcher material.</param>
        public void SetDefaultMaterial(Material material)
        {
            CacheComponents();
            baselineMaterial = material;
            defaultMaterial = material;

            if (spriteRenderer != null && !isHitFlashActive)
            {
                spriteRenderer.sharedMaterial = defaultMaterial;
            }
        }

        /// <summary>
        /// Sets the baseline <see cref="DefaultSprite"/> restored on <see cref="OnAcquire"/> and <see cref="OnRelease"/>.
        /// </summary>
        /// <param name="sprite">Baseline sprite.</param>
        public void SetDefaultSprite(Sprite sprite)
        {
            CacheComponents();
            baselineSprite = sprite;
            defaultSprite = sprite;

            if (spriteRenderer != null)
            {
                spriteRenderer.sprite = defaultSprite;
            }
        }

        /// <summary>
        /// Applies an immutable per-spawn scaled maximum HP (<c>scaled_enemy_hp</c>) without mutating
        /// <see cref="EnemyConfigSO"/> assets (<c>ADR-0002</c>).
        /// </summary>
        /// <param name="scaledMaxHp">Scaled maximum HP clamped to <c>&gt;= 1</c>.</param>
        public void SetScaledMaxHp(float scaledMaxHp)
        {
            if (float.IsNaN(scaledMaxHp) || float.IsInfinity(scaledMaxHp))
            {
                return;
            }

            hasScaledMaxHpOverride = true;
            maxHp = Mathf.Max(1f, scaledMaxHp);
            currentHp = maxHp;
            isDead = false;
        }

        /// <summary>
        /// Sets current HP directly (clamped to <c>[0, MaxHp]</c>) and updates <see cref="IsDead"/>.
        /// </summary>
        /// <param name="hp">Target HP value.</param>
        public void SetHp(float hp)
        {
            currentHp = Mathf.Clamp(hp, 0f, maxHp);
            isDead = currentHp <= 0f;
        }

        /// <summary>
        /// Applies damage to this enemy (ignored when already dead, pooled, invulnerable, or invalid)
        /// and immediately marks <see cref="IsDead"/> before any external kill event fires.
        /// </summary>
        /// <param name="damage">Incoming positive damage amount.</param>
        /// <returns>Actual HP damage subtracted.</returns>
        public float TakeDamage(float damage)
        {
            if (isDead ||
                isPooled ||
                isInvulnerable ||
                float.IsNaN(damage) ||
                float.IsInfinity(damage) ||
                damage <= 0f)
            {
                return 0f;
            }

            float previousHp = currentHp;
            currentHp = Mathf.Max(0f, currentHp - damage);
            if (currentHp <= 0f)
            {
                isDead = true;
            }
            else
            {
                hitBounceTimer = HitBounceDuration;
            }

            return previousHp - currentHp;
        }

        /// <summary>
        /// Displaces this enemy cleanly in world space when finite and non-zero without allocating heap memory,
        /// scaling knockback resistance by archetype (<c>-50%</c> Elite, <c>-80%</c> Boss), clamping inside
        /// the default playable bounds, and synchronizing <see cref="Rigidbody2D.position"/> if attached.
        /// </summary>
        /// <param name="displacement">World-space knockback displacement vector.</param>
        public void ApplyKnockback(Vector2 displacement)
        {
            if (isPooled ||
                float.IsNaN(displacement.x) ||
                float.IsInfinity(displacement.x) ||
                float.IsNaN(displacement.y) ||
                float.IsInfinity(displacement.y) ||
                displacement.sqrMagnitude <= 0f)
            {
                return;
            }

            float resistanceScale = knockbackScaleOverride >= 0f
                ? knockbackScaleOverride
                : GetKnockbackScaleForType(enemyType);
            Vector2 scaledDisplacement = displacement * resistanceScale;

            Vector3 currentPosition = transform.position;
            const float safeClampX = 23.75f;
            const float safeClampY = 15.75f;
            Vector3 nextPosition = new Vector3(
                Mathf.Clamp(currentPosition.x + scaledDisplacement.x, -safeClampX, safeClampX),
                Mathf.Clamp(currentPosition.y + scaledDisplacement.y, -safeClampY, safeClampY),
                currentPosition.z);
            transform.position = nextPosition;

            if (rb2D != null)
            {
                if (rb2D.bodyType == RigidbodyType2D.Dynamic)
                {
                    rb2D.linearVelocity = Vector2.zero;
                }

                rb2D.position = new Vector2(nextPosition.x, nextPosition.y);
            }
        }

        /// <summary>
        /// Sets world-space XY position during kinematic steering without calling <see cref="Physics2D.SyncTransforms"/>.
        /// Ensures zero residual Box2D velocity pushes the enemy away from its steered path.
        /// </summary>
        /// <param name="worldPosition">Target world-space XY coordinate.</param>
        public void SetSteeredPosition(Vector2 worldPosition)
        {
            Vector3 currentPosition = transform.position;
            transform.position = new Vector3(worldPosition.x, worldPosition.y, currentPosition.z);
            if (rb2D != null)
            {
                if (rb2D.bodyType != RigidbodyType2D.Kinematic)
                {
                    rb2D.bodyType = RigidbodyType2D.Kinematic;
                }

                if (rb2D.linearVelocity.sqrMagnitude > 0f)
                {
                    rb2D.linearVelocity = Vector2.zero;
                }

                rb2D.position = worldPosition;
            }
        }

        /// <summary>
        /// Advances zero-GC procedural squash/stretch, walk tilt, Boss windup pulse, and hit-recoil animations.
        /// </summary>
        /// <param name="deltaTime">Clamped simulation step in seconds.</param>
        /// <param name="phaseOffset">Deterministic per-slot phase offset in radians.</param>
        /// <param name="isBossTelegraphing">Whether an active Boss <c>[!]</c> telegraph windup is playing.</param>
        public void TickMotionAnimation(float deltaTime, float phaseOffset, bool isBossTelegraphing)
        {
            if (isPooled || isDead || deltaTime <= 0f || float.IsNaN(deltaTime) || float.IsInfinity(deltaTime))
            {
                return;
            }

            animClock += deltaTime;
            if (hitBounceTimer > 0f)
            {
                hitBounceTimer = Mathf.Max(0f, hitBounceTimer - deltaTime);
            }

            float t = animClock + phaseOffset;
            float scaleX = 1f;
            float scaleY = 1f;
            float tiltDeg = 0f;

            switch (enemyType)
            {
                case EnemyType.Bat:
                {
                    float flap = Mathf.Sin(t * 12f);
                    scaleX = 1f + flap * 0.13f;
                    scaleY = 1f - flap * 0.11f;
                    tiltDeg = Mathf.Cos(t * 6f) * 7f;
                    break;
                }
                case EnemyType.Skeleton:
                {
                    float step = Mathf.Sin(t * 9.5f);
                    float hop = Mathf.Abs(step);
                    scaleY = 0.96f + hop * 0.09f;
                    scaleX = 1.03f - hop * 0.06f;
                    tiltDeg = step * 7.5f;
                    break;
                }
                case EnemyType.PumpkinGhoul:
                {
                    float stomp = Mathf.Sin(t * 5.2f);
                    scaleY = 1f - Mathf.Abs(stomp) * 0.10f;
                    scaleX = 1f + Mathf.Abs(stomp) * 0.09f;
                    tiltDeg = stomp * 5f;
                    break;
                }
                case EnemyType.ElitePumpkinLord:
                {
                    float floatWave = Mathf.Sin(t * 4.2f);
                    scaleY = 1f + floatWave * 0.07f;
                    scaleX = 1f - floatWave * 0.05f;
                    tiltDeg = Mathf.Cos(t * 2.8f) * 4.5f;
                    if (eliteAuraRenderer != null && eliteAuraRenderer.enabled)
                    {
                        float auraPulse = 0.94f + 0.12f * Mathf.Sin(t * 5.5f);
                        eliteAuraRenderer.transform.localScale = new Vector3(auraPulse, auraPulse, 1f);
                    }

                    break;
                }
                case EnemyType.LordOfShadows:
                {
                    if (isBossTransforming)
                    {
                        float transformPulse = 1.18f + 0.14f * Mathf.Sin(t * 28f);
                        scaleX = transformPulse;
                        scaleY = transformPulse;
                        tiltDeg = Mathf.Sin(t * 36f) * 9.5f;
                    }
                    else if (isBossTelegraphing)
                    {
                        float surge = (isBossPhase2Enraged ? 1.18f : 1.12f) + 0.10f * Mathf.Sin(t * 22f);
                        scaleX = surge;
                        scaleY = surge;
                        tiltDeg = Mathf.Sin(t * 26f) * 6.0f;
                    }
                    else if (isBossPhase2Enraged)
                    {
                        float hover = Mathf.Sin(t * 5.2f);
                        scaleY = 1.08f + hover * 0.08f;
                        scaleX = 1.06f - hover * 0.06f;
                        tiltDeg = Mathf.Cos(t * 3.8f) * 6.0f;
                    }
                    else
                    {
                        float hover = Mathf.Sin(t * 3.4f);
                        scaleY = 1f + hover * 0.06f;
                        scaleX = 1f - hover * 0.04f;
                        tiltDeg = Mathf.Cos(t * 2.2f) * 4.5f;
                    }

                    if (isBossPhase2Enraged && eliteAuraRenderer != null && eliteAuraRenderer.enabled)
                    {
                        float auraPulse = 1.15f + 0.18f * Mathf.Sin(t * 7.5f);
                        eliteAuraRenderer.transform.localScale = new Vector3(auraPulse, auraPulse, 1f);
                    }

                    break;
                }
                default:
                {
                    float idle = Mathf.Sin(t * 6f);
                    scaleY = 1f + idle * 0.05f;
                    scaleX = 1f - idle * 0.04f;
                    break;
                }
            }

            if (hitBounceTimer > 0f)
            {
                float ratio = hitBounceTimer / HitBounceDuration;
                scaleX += 0.20f * ratio;
                scaleY -= 0.16f * ratio;
            }

            transform.localScale = new Vector3(Mathf.Max(0.70f, scaleX), Mathf.Max(0.70f, scaleY), 1f);
            transform.localRotation = Quaternion.Euler(0f, 0f, tiltDeg);
        }

        /// <summary>
        /// Updates horizontal facing flip without allocating or calling <c>GetComponent</c>.
        /// </summary>
        /// <param name="flipX">True when facing left toward the player.</param>
        public void SetFlipX(bool flipX)
        {
            if (spriteRenderer != null && spriteRenderer.flipX != flipX)
            {
                spriteRenderer.flipX = flipX;
            }
        }

        private static float GetKnockbackScaleForType(EnemyType type)
        {
            switch (type)
            {
                case EnemyType.ElitePumpkinLord:
                    return 0.50f;
                case EnemyType.LordOfShadows:
                    return 0.20f;
                default:
                    return 1.0f;
            }
        }

        /// <summary>
        /// Sets the runtime movement speed multiplier for pacing or Boss Phase 2 scaling (reset on acquire/release).
        /// </summary>
        public void SetRuntimeSpeedMultiplier(float multiplier)
        {
            if (float.IsNaN(multiplier) || float.IsInfinity(multiplier))
            {
                return;
            }

            runtimeSpeedMultiplier = Mathf.Clamp(multiplier, 0.25f, 3.0f);
        }

        /// <summary>
        /// Overrides knockback displacement scale for high Pace Tiers (<c>&lt; 0</c> restores archetype default).
        /// </summary>
        public void SetKnockbackScaleOverride(float scale)
        {
            if (float.IsNaN(scale) || float.IsInfinity(scale))
            {
                return;
            }

            knockbackScaleOverride = scale < 0f ? -1f : Mathf.Clamp(scale, 0.1f, 1.0f);
        }

        /// <summary>
        /// Sets whether the Boss is mid-Phase-2 transformation animation pulse.
        /// </summary>
        public void SetBossTransforming(bool transforming)
        {
            isBossTransforming = transforming;
        }

        /// <summary>
        /// Toggles Boss Phase 2 crimson recolor &amp; optional enraged foot aura without runtime material cloning.
        /// </summary>
        public void SetBossPhase2Visual(bool enraged, Sprite auraSprite = null, Material auraMaterial = null)
        {
            CacheComponents();
            isBossPhase2Enraged = enraged;

            if (spriteRenderer != null)
            {
                spriteRenderer.color = enraged ? BossPhase2SpriteTint : Color.white;
            }

            if (auraSprite != null)
            {
                activeAuraSprite = auraSprite;
            }

            if (auraMaterial != null)
            {
                activeAuraMaterial = auraMaterial;
            }

            SyncAuraRenderer(enableComponents: !isPooled);
        }

        /// <summary>
        /// Sets whether body contact with this enemy counts as a telegraphed Boss <c>[!]</c> strike
        /// (reset to <c>false</c> on acquire/release).
        /// </summary>
        /// <param name="telegraphed">True during an active telegraphed Boss strike window.</param>
        public void SetTelegraphedBossContact(bool telegraphed)
        {
            isTelegraphedBossContact = telegraphed;
        }

        /// <summary>
        /// Sets the runtime invulnerability flag (reset on acquire/release).
        /// </summary>
        /// <param name="invulnerable">Whether incoming damage should be ignored.</param>
        public void SetInvulnerable(bool invulnerable)
        {
            isInvulnerable = invulnerable;
        }

        /// <summary>
        /// Toggles the hit-flash visual state using <see cref="SpriteRenderer.sharedMaterial"/> so SRP Batcher stays intact.
        /// </summary>
        /// <param name="active">True to show hit-flash material; false to restore <see cref="DefaultMaterial"/>.</param>
        /// <param name="hitFlashMaterial">Shared hit-flash material to assign when <paramref name="active"/> is true.</param>
        public void SetHitFlash(bool active, Material hitFlashMaterial = null)
        {
            CacheComponents();
            isHitFlashActive = active;
            if (!active)
            {
                hitFlashTimer = 0f;
            }

            if (spriteRenderer != null)
            {
                spriteRenderer.sharedMaterial = active && hitFlashMaterial != null
                    ? hitFlashMaterial
                    : defaultMaterial;
            }
        }

        /// <summary>
        /// Activates a timed SRP-Batcher hit-flash by swapping <see cref="SpriteRenderer.sharedMaterial"/>
        /// to <paramref name="hitFlashMaterial"/> for <paramref name="duration"/> seconds.
        /// </summary>
        /// <param name="hitFlashMaterial">Shared URP 2D hit-flash material (never <c>MaterialPropertyBlock</c> or <c>.material</c>).</param>
        /// <param name="duration">Flash duration in seconds (default <c>0.08s</c>).</param>
        public void TriggerHitFlash(Material hitFlashMaterial, float duration = DefaultHitFlashDuration)
        {
            CacheComponents();

            if (hitFlashMaterial == null)
            {
                SetHitFlash(false);
                return;
            }

            float safeDuration = !float.IsNaN(duration) && !float.IsInfinity(duration)
                ? duration
                : DefaultHitFlashDuration;

            if (safeDuration <= 0f)
            {
                SetHitFlash(false);
                return;
            }

            hitFlashTimer = safeDuration;
            SetHitFlash(true, hitFlashMaterial);
        }

        /// <summary>
        /// Advances the timed hit-flash countdown by <paramref name="deltaTime"/> seconds and restores
        /// <see cref="DefaultMaterial"/> via <see cref="SetHitFlash(bool, Material)"/> once expired.
        /// </summary>
        /// <param name="deltaTime">Elapsed frame delta time in seconds.</param>
        /// <returns><c>true</c> while the hit-flash remains active; <c>false</c> once expired or inactive.</returns>
        public bool TickHitFlash(float deltaTime)
        {
            if (!isHitFlashActive && hitFlashTimer <= 0f)
            {
                return false;
            }

            if (float.IsNaN(deltaTime) || float.IsInfinity(deltaTime) || deltaTime <= 0f)
            {
                return isHitFlashActive;
            }

            hitFlashTimer -= deltaTime;
            if (hitFlashTimer <= 0.0001f)
            {
                hitFlashTimer = 0f;
                SetHitFlash(false);
            }

            return isHitFlashActive;
        }

        /// <inheritdoc />
        public void OnAcquire()
        {
            CacheComponents();
            generationId = generationId == uint.MaxValue ? 1u : generationId + 1u;
            isPooled = false;
            AssignEnemyLayerIfDefined();
            ResetRuntimeState(enableComponents: true);
        }

        /// <inheritdoc />
        public void OnRelease()
        {
            CacheComponents();
            if (activeConfig != defaultConfig || hasScaledMaxHpOverride)
            {
                ApplyConfig(defaultConfig);
            }

            isPooled = true;
            ResetRuntimeState(enableComponents: false);
        }

        private void ResetRuntimeState(bool enableComponents)
        {
            transform.position = Vector3.zero;
            transform.rotation = Quaternion.identity;
            transform.localScale = Vector3.one;

            if (rb2D != null)
            {
                rb2D.bodyType = RigidbodyType2D.Kinematic;
                rb2D.useFullKinematicContacts = true;
                rb2D.gravityScale = 0f;
                rb2D.constraints = RigidbodyConstraints2D.FreezeRotation;
                rb2D.linearVelocity = Vector2.zero;
                rb2D.angularVelocity = 0f;
            }

            currentHp = maxHp;
            runtimeSpeedMultiplier = 1f;
            knockbackScaleOverride = -1f;
            isBossPhase2Enraged = false;
            isBossTransforming = false;
            isDead = false;
            isInvulnerable = false;
            isHitFlashActive = false;
            hitFlashTimer = 0f;
            animClock = 0f;
            hitBounceTimer = 0f;
            isTelegraphedBossContact = false;

            if (spriteRenderer != null)
            {
                spriteRenderer.sprite = defaultSprite;
                spriteRenderer.color = Color.white;
                spriteRenderer.flipX = false;
                spriteRenderer.sharedMaterial = defaultMaterial;
                spriteRenderer.enabled = enableComponents;
            }

            if (enemyCollider != null)
            {
                enemyCollider.isTrigger = true;
                enemyCollider.enabled = enableComponents;
            }

            if (trailRenderer != null)
            {
                trailRenderer.Clear();
                trailRenderer.enabled = enableComponents;
            }

            SyncColliderRadius();
            SyncAuraRenderer(enableComponents);
        }

        private void SyncColliderRadius()
        {
            if (!(enemyCollider is CircleCollider2D circle))
            {
                return;
            }

            switch (enemyType)
            {
                case EnemyType.LordOfShadows:
                    circle.radius = DefaultBossColliderRadius;
                    break;
                case EnemyType.ElitePumpkinLord:
                    circle.radius = DefaultEliteColliderRadius;
                    break;
                default:
                    circle.radius = DefaultRegularColliderRadius;
                    break;
            }
        }

        private void SyncAuraRenderer(bool enableComponents)
        {
            if (eliteAuraRenderer == null)
            {
                return;
            }

            bool showAura = enableComponents && activeAuraSprite != null;
            eliteAuraRenderer.sprite = showAura ? activeAuraSprite : null;
            eliteAuraRenderer.sharedMaterial = activeAuraMaterial != null
                ? activeAuraMaterial
                : (defaultMaterial != null ? defaultMaterial : baselineMaterial);
            eliteAuraRenderer.color = isBossPhase2Enraged ? BossPhase2AuraTint : Color.white;
            eliteAuraRenderer.transform.localScale = Vector3.one;
            eliteAuraRenderer.enabled = showAura;
        }

        private void AssignEnemyLayerIfDefined()
        {
            int enemyLayer = LayerMask.NameToLayer(EnemyLayerName);
            if (enemyLayer >= 0)
            {
                gameObject.layer = enemyLayer;
            }
        }
    }
}
