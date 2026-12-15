using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace LastSpark.Foundation.Pooling
{
    /// <summary>
    /// Zero-GC visual presentation payload passed into <see cref="PooledProjectile.ApplyPresentation"/>
    /// without coupling Foundation pooling to Feature config classes.
    /// </summary>
    public readonly struct ProjectilePresentation
    {
        /// <summary>Optional sprite override for this flight state (<c>null</c> keeps baseline sprite).</summary>
        public readonly Sprite Sprite;

        /// <summary>SRP-Batcher shared material (<c>null</c> keeps baseline material).</summary>
        public readonly Material SharedMaterial;

        /// <summary>Fallback <see cref="SpriteRenderer.color"/> applied when <see cref="Sprite"/> is <c>null</c>.</summary>
        public readonly Color FallbackSpriteColor;

        /// <summary>Leading trail color.</summary>
        public readonly Color TrailStartColor;

        /// <summary>Trailing tail color.</summary>
        public readonly Color TrailEndColor;

        /// <summary>Trail width multiplier in world units.</summary>
        public readonly float TrailWidth;

        /// <summary>Trail fade time in seconds.</summary>
        public readonly float TrailTime;

        /// <summary>Sprite sorting order (<c>TrailRenderer</c> renders at <c>SortingOrder - 1</c>).</summary>
        public readonly int SortingOrder;

        /// <summary>Constructs a complete zero-GC <see cref="ProjectilePresentation"/> payload.</summary>
        public ProjectilePresentation(
            Sprite sprite,
            Material sharedMaterial,
            Color fallbackSpriteColor,
            Color trailStartColor,
            Color trailEndColor,
            float trailWidth,
            float trailTime,
            int sortingOrder)
        {
            Sprite = sprite;
            SharedMaterial = sharedMaterial;
            FallbackSpriteColor = fallbackSpriteColor;
            TrailStartColor = trailStartColor;
            TrailEndColor = trailEndColor;
            TrailWidth = trailWidth > 0f ? trailWidth : 0.14f;
            TrailTime = trailTime > 0f ? trailTime : 0.18f;
            SortingOrder = sortingOrder;
        }
    }
    /// <summary>
    /// Flight and lifetime archetype for a pooled <see cref="PooledProjectile"/> instance.
    /// </summary>
    public enum ProjectileFlightMode
    {
        /// <summary>Moves linearly along a fixed launch direction until range, pierce, or bounds expiry.</summary>
        Linear = 0,

        /// <summary>Travels outbound along launch direction, then steers back toward live player position.</summary>
        Boomerang = 1,

        /// <summary>Short-lived pooled radial fire wave centered on the player for Ember Nova.</summary>
        RadialPulse = 2
    }

    /// <summary>
    /// Pooled projectile component implementing <see cref="IPoolable"/>.
    /// Synchronously resets transform, <see cref="Rigidbody2D.linearVelocity"/>, <see cref="SpriteRenderer"/>,
    /// <see cref="Collider2D"/>, optional <see cref="TrailRenderer"/>, and zero-GC flight/hit-ledger state
    /// on acquire and release.
    /// </summary>
    /// <example>
    /// <code>
    /// if (poolService.TryAcquireProjectile(spawnPos, out PoolHandle handle, out PooledProjectile projectile))
    /// {
    ///     // Configure velocity/damage, then release or let FIFO recycle handle exhaustion.
    ///     poolService.Release(handle);
    /// }
    /// </code>
    /// </example>
    public sealed class PooledProjectile : MonoBehaviour, IPoolable
    {
        /// <summary>Physics2D layer name assigned to acquired projectiles when present in TagManager.</summary>
        public const string ProjectileLayerName = "Projectile";

        [Header("Default Presentation")]
        [SerializeField]
        private Material defaultMaterial;

        [SerializeField]
        private Sprite defaultSprite;

        [Header("Cached Components (Auto-Resolved if Unassigned)")]
        [SerializeField]
        private SpriteRenderer spriteRenderer;

        [SerializeField]
        private Collider2D projectileCollider;

        [SerializeField]
        private Rigidbody2D rb2D;

        [SerializeField]
        private TrailRenderer trailRenderer;

        private const int MaxTrackedHitsPerTrip = 128;
        private const float DefaultTrailTime = 0.18f;
        private const float DefaultTrailWidth = 0.14f;
        private const int DefaultProjectileSortingOrder = 7;

        private static readonly Color DefaultEmberBaseColor = new Color32(255, 179, 71, 255);
        private static readonly Color DefaultEmberCoreColor = new Color32(255, 243, 176, 255);

        private readonly EntityId[] hitEntityIds = new EntityId[MaxTrackedHitsPerTrip];
        private int hitEntityCount;

        private bool isPooled = true;
        private uint generationId;
        private bool componentsCached;
        private Material defaultTrailMaterial;

        private string weaponId = string.Empty;
        private ProjectileFlightMode flightMode = ProjectileFlightMode.Linear;
        private Vector2 direction = Vector2.right;
        private float speed;
        private float returnSpeed;
        private float maxRange;
        private float traveledDistance;
        private float hitRadius;
        private float knockbackDistance;
        private int remainingHits;
        private bool isReturning;
        private bool reachedReturnTarget;
        private bool canSplitOnFirstHit;
        private bool isSplitChild;
        private bool isSynergyEmpowered;
        private float age;
        private float maxLifetime;

        /// <inheritdoc />
        public uint GenerationId => generationId;

        /// <inheritdoc />
        public bool IsPooled => isPooled;

        /// <summary>Cached baseline material restored on acquire and release.</summary>
        public Material DefaultMaterial => defaultMaterial;

        /// <summary>Cached baseline sprite restored on acquire and release.</summary>
        public Sprite DefaultSprite => defaultSprite;

        /// <summary>Cached <see cref="SpriteRenderer"/> component, if present.</summary>
        public SpriteRenderer SpriteRenderer => spriteRenderer;

        /// <summary>Cached <see cref="Collider2D"/> component, if present.</summary>
        public Collider2D ProjectileCollider => projectileCollider;

        /// <summary>Cached <see cref="Rigidbody2D"/> component, if present.</summary>
        public Rigidbody2D Rb2D => rb2D;

        /// <summary>Cached optional <see cref="TrailRenderer"/> component, if present.</summary>
        public TrailRenderer TrailRenderer => trailRenderer;

        /// <summary>Weapon identifier that spawned this projectile.</summary>
        public string WeaponId => weaponId;

        /// <summary>Active flight mode (<see cref="ProjectileFlightMode"/>).</summary>
        public ProjectileFlightMode FlightMode => flightMode;

        /// <summary>Current normalized flight direction.</summary>
        public Vector2 Direction => direction;

        /// <summary>Outbound flight speed in world units per second.</summary>
        public float Speed => speed;

        /// <summary>Boomerang return speed in world units per second.</summary>
        public float ReturnSpeed => returnSpeed;

        /// <summary>Maximum outbound travel distance before expiry or boomerang turnaround.</summary>
        public float MaxRange => maxRange;

        /// <summary>Accumulated outbound travel distance in world units.</summary>
        public float TraveledDistance => traveledDistance;

        /// <summary>Overlap hit detection radius in world units.</summary>
        public float HitRadius => hitRadius;

        /// <summary>Knockback distance impulse applied on hit in world units.</summary>
        public float KnockbackDistance => knockbackDistance;

        /// <summary>Remaining target hits before release (<c>&lt;= 0</c> triggers release).</summary>
        public int RemainingHits => remainingHits;

        /// <summary>Whether a boomerang projectile is currently on its return trip.</summary>
        public bool IsReturning => isReturning;

        /// <summary>Whether a returning boomerang has reached the player catch radius.</summary>
        public bool ReachedReturnTarget => reachedReturnTarget;

        /// <summary>Whether this projectile can spawn a split sub-bolt on its next hit.</summary>
        public bool CanSplitOnFirstHit => canSplitOnFirstHit;

        /// <summary>Whether this projectile was spawned as a split sub-bolt (prevents recursive splitting).</summary>
        public bool IsSplitChild => isSplitChild;

        /// <summary>Whether this projectile was launched in a <c>synergy_empowered</c> state.</summary>
        public bool IsSynergyEmpowered => isSynergyEmpowered;

        /// <summary>Elapsed active age in seconds for the current checkout.</summary>
        public float Age => age;

        /// <summary>Maximum active lifetime in seconds before safety release.</summary>
        public float MaxLifetime => maxLifetime;

        /// <summary>Number of unique enemies recorded in the current trip hit ledger.</summary>
        public int HitEntityCount => hitEntityCount;

        private void Awake()
        {
            CacheComponents();
        }

        /// <summary>
        /// Resolves and caches attached components and baseline presentation state.
        /// Safe to call multiple times in EditMode or PlayMode.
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

            if (projectileCollider == null)
            {
                projectileCollider = GetComponent<Collider2D>();
            }

            if (rb2D == null)
            {
                rb2D = GetComponent<Rigidbody2D>();
            }

            if (trailRenderer == null)
            {
                trailRenderer = GetComponent<TrailRenderer>();
                if (trailRenderer == null)
                {
                    trailRenderer = gameObject.AddComponent<TrailRenderer>();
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

                spriteRenderer.shadowCastingMode = ShadowCastingMode.Off;
                spriteRenderer.receiveShadows = false;
            }

            if (trailRenderer != null)
            {
                ConfigureDefaultTrailProperties(trailRenderer);
                if (defaultTrailMaterial == null)
                {
                    defaultTrailMaterial = trailRenderer.sharedMaterial != null
                        ? trailRenderer.sharedMaterial
                        : defaultMaterial;
                }
            }

            componentsCached = true;
        }

        /// <inheritdoc />
        public void OnAcquire()
        {
            CacheComponents();
            generationId = generationId == uint.MaxValue ? 1u : generationId + 1u;
            isPooled = false;
            AssignProjectileLayerIfDefined();
            ResetRuntimeState(enableComponents: true);
        }

        /// <inheritdoc />
        public void OnRelease()
        {
            CacheComponents();
            isPooled = true;
            ResetRuntimeState(enableComponents: false);
        }

        /// <summary>
        /// Configures this pooled projectile for linear flight (Lantern Bolt or non-boomerang Reaper Scythe).
        /// </summary>
        public void ConfigureLinear(
            string sourceWeaponId,
            Vector2 launchDirection,
            float travelSpeed,
            float rangeLimit,
            float overlapHitRadius,
            int maxHitCount,
            float knockback,
            bool allowSplitOnFirstHit,
            bool splitChild,
            bool synergyEmpowered,
            float visualScale = 1f,
            float lifetimeLimit = 5f)
        {
            Vector2 safeDir = launchDirection.sqrMagnitude > 1e-8f ? launchDirection.normalized : Vector2.right;
            weaponId = sourceWeaponId ?? string.Empty;
            flightMode = ProjectileFlightMode.Linear;
            direction = safeDir;
            speed = Mathf.Max(0f, travelSpeed);
            returnSpeed = 0f;
            maxRange = Mathf.Max(0.01f, rangeLimit);
            traveledDistance = 0f;
            hitRadius = Mathf.Max(0.05f, overlapHitRadius);
            knockbackDistance = Mathf.Max(0f, knockback);
            remainingHits = Mathf.Max(1, maxHitCount);
            isReturning = false;
            reachedReturnTarget = false;
            canSplitOnFirstHit = allowSplitOnFirstHit && !splitChild;
            isSplitChild = splitChild;
            isSynergyEmpowered = synergyEmpowered;
            age = 0f;
            maxLifetime = Mathf.Max(0.05f, lifetimeLimit);
            ClearHitHistory();

            float safeScale = visualScale > 0f ? visualScale : 1f;
            transform.localScale = new Vector3(safeScale, safeScale, 1f);
            float angleDeg = Mathf.Atan2(safeDir.y, safeDir.x) * Mathf.Rad2Deg;
            transform.rotation = Quaternion.Euler(0f, 0f, angleDeg);
        }

        /// <summary>
        /// Configures this pooled projectile for boomerang flight (Reaper Scythe Lv3 / Lv2+Surge)
        /// that tracks live player position on the return sweep.
        /// </summary>
        public void ConfigureBoomerang(
            string sourceWeaponId,
            Vector2 launchDirection,
            float outboundSpeed,
            float returnTrackSpeed,
            float outboundRange,
            float overlapHitRadius,
            float knockback,
            bool synergyEmpowered,
            float visualScale = 1f,
            float lifetimeLimit = 8f)
        {
            Vector2 safeDir = launchDirection.sqrMagnitude > 1e-8f ? launchDirection.normalized : Vector2.right;
            weaponId = sourceWeaponId ?? string.Empty;
            flightMode = ProjectileFlightMode.Boomerang;
            direction = safeDir;
            speed = Mathf.Max(0f, outboundSpeed);
            returnSpeed = Mathf.Max(speed, returnTrackSpeed);
            maxRange = Mathf.Max(0.01f, outboundRange);
            traveledDistance = 0f;
            hitRadius = Mathf.Max(0.05f, overlapHitRadius);
            knockbackDistance = Mathf.Max(0f, knockback);
            remainingHits = int.MaxValue;
            isReturning = false;
            reachedReturnTarget = false;
            canSplitOnFirstHit = false;
            isSplitChild = false;
            isSynergyEmpowered = synergyEmpowered;
            age = 0f;
            maxLifetime = Mathf.Max(0.05f, lifetimeLimit);
            ClearHitHistory();

            float safeScale = visualScale > 0f ? visualScale : 1f;
            transform.localScale = new Vector3(safeScale, safeScale, 1f);
            float angleDeg = Mathf.Atan2(safeDir.y, safeDir.x) * Mathf.Rad2Deg;
            transform.rotation = Quaternion.Euler(0f, 0f, angleDeg);
        }

        /// <summary>
        /// Configures this pooled projectile as a short-lived Ember Nova radial pulse wave.
        /// </summary>
        public void ConfigureRadialPulse(
            string sourceWeaponId,
            float pulseRadius,
            float knockback,
            bool synergyEmpowered,
            float pulseLifetime = 0.25f)
        {
            weaponId = sourceWeaponId ?? string.Empty;
            flightMode = ProjectileFlightMode.RadialPulse;
            direction = Vector2.right;
            speed = 0f;
            returnSpeed = 0f;
            maxRange = Mathf.Max(0.1f, pulseRadius);
            traveledDistance = 0f;
            hitRadius = Mathf.Max(0.1f, pulseRadius);
            knockbackDistance = Mathf.Max(0f, knockback);
            remainingHits = int.MaxValue;
            isReturning = false;
            reachedReturnTarget = false;
            canSplitOnFirstHit = false;
            isSplitChild = false;
            isSynergyEmpowered = synergyEmpowered;
            age = 0f;
            maxLifetime = Mathf.Max(0.05f, pulseLifetime);
            ClearHitHistory();

            float diameter = hitRadius * 2f;
            transform.localScale = new Vector3(diameter, diameter, 1f);
            transform.rotation = Quaternion.identity;
        }

        /// <summary>
        /// Advances projectile flight without calling <see cref="Physics2D.SyncTransforms"/> or allocating GC.
        /// </summary>
        public void AdvanceFlight(float dt, Vector2 livePlayerPosition, float returnCatchRadius = 0.5f)
        {
            if (isPooled || dt <= 0f)
            {
                return;
            }

            age += dt;

            if (flightMode == ProjectileFlightMode.RadialPulse)
            {
                transform.position = new Vector3(livePlayerPosition.x, livePlayerPosition.y, 0f);
                return;
            }

            Vector3 currentPos3 = transform.position;
            Vector2 currentPos2 = new Vector2(currentPos3.x, currentPos3.y);

            if (flightMode == ProjectileFlightMode.Linear)
            {
                float step = speed * dt;
                Vector2 nextPos = currentPos2 + direction * step;
                transform.position = new Vector3(nextPos.x, nextPos.y, currentPos3.z);
                traveledDistance += step;
                return;
            }

            // Boomerang mode
            if (!isReturning)
            {
                float step = speed * dt;
                Vector2 nextPos = currentPos2 + direction * step;
                transform.position = new Vector3(nextPos.x, nextPos.y, currentPos3.z);
                traveledDistance += step;

                if (traveledDistance >= maxRange)
                {
                    isReturning = true;
                    ClearHitHistory();
                }

                return;
            }

            Vector2 toPlayer = livePlayerPosition - currentPos2;
            float catchRadius = Mathf.Max(0.1f, returnCatchRadius);
            float distSqr = toPlayer.sqrMagnitude;
            if (distSqr <= catchRadius * catchRadius)
            {
                reachedReturnTarget = true;
                return;
            }

            Vector2 returnDir = toPlayer / Mathf.Sqrt(distSqr);
            direction = returnDir;
            float returnStep = returnSpeed * dt;
            if (returnStep * returnStep >= distSqr)
            {
                transform.position = new Vector3(livePlayerPosition.x, livePlayerPosition.y, currentPos3.z);
                reachedReturnTarget = true;
                return;
            }

            Vector2 nextReturnPos = currentPos2 + returnDir * returnStep;
            transform.position = new Vector3(nextReturnPos.x, nextReturnPos.y, currentPos3.z);
        }

        /// <summary>
        /// Returns <c>true</c> if <paramref name="entityId"/> has already been hit during the current trip.
        /// </summary>
        public bool HasHitEntity(EntityId entityId)
        {
            for (int i = 0; i < hitEntityCount; i++)
            {
                if (hitEntityIds[i] == entityId)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Records a hit against <paramref name="entityId"/> and decrements <see cref="RemainingHits"/>.
        /// Returns <c>false</c> when no hits remain or <paramref name="entityId"/> was already struck.
        /// </summary>
        public bool RegisterHitEntity(EntityId entityId)
        {
            if (remainingHits <= 0 || entityId == EntityId.None || HasHitEntity(entityId))
            {
                return false;
            }

            if (hitEntityCount < hitEntityIds.Length)
            {
                hitEntityIds[hitEntityCount++] = entityId;
            }

            if (remainingHits != int.MaxValue)
            {
                remainingHits--;
            }

            return true;
        }

        /// <summary>
        /// Records <paramref name="entityId"/> as ignored in the per-trip hit ledger without consuming a hit
        /// (used so a split sub-bolt skips the primary target it spawned on).
        /// </summary>
        public void IgnoreEntity(EntityId entityId)
        {
            if (entityId == EntityId.None || HasHitEntity(entityId))
            {
                return;
            }

            if (hitEntityCount < hitEntityIds.Length)
            {
                hitEntityIds[hitEntityCount++] = entityId;
            }
        }

        /// <summary>
        /// Clears the per-trip hit history (used when a boomerang transitions from outbound to return).
        /// </summary>
        public void ClearHitHistory()
        {
            if (hitEntityCount > 0)
            {
                Array.Clear(hitEntityIds, 0, hitEntityCount);
                hitEntityCount = 0;
            }
        }

        /// <summary>
        /// Disables further splitting on this projectile after spawning its single split sub-bolt.
        /// </summary>
        public void ConsumeSplit()
        {
            canSplitOnFirstHit = false;
        }

        /// <summary>
        /// Applies SRP-Batcher-safe visual sprite, shared material, and Ember-to-Inferno trail state
        /// from <paramref name="presentation"/> without allocating materials or GC gradients.
        /// </summary>
        public void ApplyPresentation(in ProjectilePresentation presentation, bool synergyEmpowered)
        {
            CacheComponents();
            isSynergyEmpowered = synergyEmpowered;

            Material sharedMat = presentation.SharedMaterial != null
                ? presentation.SharedMaterial
                : defaultMaterial;
            Sprite resolvedSprite = presentation.Sprite;
            int sortingOrder = presentation.SortingOrder;

            if (spriteRenderer != null)
            {
                if (sharedMat != null)
                {
                    spriteRenderer.sharedMaterial = sharedMat;
                }

                spriteRenderer.sortingOrder = sortingOrder;
                if (resolvedSprite != null)
                {
                    spriteRenderer.sprite = resolvedSprite;
                    spriteRenderer.color = Color.white;
                }
                else
                {
                    spriteRenderer.sprite = defaultSprite;
                    spriteRenderer.color = presentation.FallbackSpriteColor;
                }
            }

            if (trailRenderer != null)
            {
                Material resolvedTrailMat = presentation.SharedMaterial != null
                    ? presentation.SharedMaterial
                    : (defaultTrailMaterial != null ? defaultTrailMaterial : defaultMaterial);
                if (resolvedTrailMat != null)
                {
                    trailRenderer.sharedMaterial = resolvedTrailMat;
                }

                trailRenderer.sortingOrder = sortingOrder - 1;
                trailRenderer.time = presentation.TrailTime;
                trailRenderer.widthMultiplier = presentation.TrailWidth;
                trailRenderer.startColor = presentation.TrailStartColor;
                trailRenderer.endColor = presentation.TrailEndColor;

                trailRenderer.Clear();
                trailRenderer.enabled = !isPooled && flightMode != ProjectileFlightMode.RadialPulse;
            }
        }

        private void ResetRuntimeState(bool enableComponents)
        {
            transform.position = Vector3.zero;
            transform.rotation = Quaternion.identity;
            transform.localScale = Vector3.one;

            if (rb2D != null)
            {
                rb2D.linearVelocity = Vector2.zero;
                rb2D.angularVelocity = 0f;
            }

            if (spriteRenderer != null)
            {
                spriteRenderer.sprite = defaultSprite;
                spriteRenderer.color = Color.white;
                spriteRenderer.flipX = false;
                spriteRenderer.sharedMaterial = defaultMaterial;
                spriteRenderer.sortingOrder = DefaultProjectileSortingOrder;
                spriteRenderer.enabled = enableComponents;
            }

            if (projectileCollider != null)
            {
                projectileCollider.isTrigger = true;
                projectileCollider.enabled = enableComponents;
            }

            if (trailRenderer != null)
            {
                ConfigureDefaultTrailProperties(trailRenderer);
                Material baselineTrailMat = defaultTrailMaterial != null ? defaultTrailMaterial : defaultMaterial;
                if (baselineTrailMat != null)
                {
                    trailRenderer.sharedMaterial = baselineTrailMat;
                }

                trailRenderer.Clear();
                trailRenderer.enabled = false;
            }

            weaponId = string.Empty;
            flightMode = ProjectileFlightMode.Linear;
            direction = Vector2.right;
            speed = 0f;
            returnSpeed = 0f;
            maxRange = 0f;
            traveledDistance = 0f;
            hitRadius = 0f;
            knockbackDistance = 0f;
            remainingHits = 0;
            isReturning = false;
            reachedReturnTarget = false;
            canSplitOnFirstHit = false;
            isSplitChild = false;
            isSynergyEmpowered = false;
            age = 0f;
            maxLifetime = 0f;
            ClearHitHistory();
        }

        private static void ConfigureDefaultTrailProperties(TrailRenderer trail)
        {
            trail.time = DefaultTrailTime;
            trail.widthMultiplier = DefaultTrailWidth;
            trail.minVertexDistance = 0.08f;
            trail.shadowCastingMode = ShadowCastingMode.Off;
            trail.receiveShadows = false;
            trail.emitting = true;
            trail.sortingOrder = DefaultProjectileSortingOrder - 1;
            trail.startColor = DefaultEmberCoreColor;
            trail.endColor = new Color(
                DefaultEmberBaseColor.r,
                DefaultEmberBaseColor.g,
                DefaultEmberBaseColor.b,
                0.12f);
        }

        private void AssignProjectileLayerIfDefined()
        {
            int projectileLayer = LayerMask.NameToLayer(ProjectileLayerName);
            if (projectileLayer >= 0)
            {
                gameObject.layer = projectileLayer;
            }
        }
    }
}
