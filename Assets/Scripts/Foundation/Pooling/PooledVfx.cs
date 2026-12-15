using UnityEngine;

namespace LastSpark.Foundation.Pooling
{
    /// <summary>
    /// Pooled VFX and floating feedback component implementing <see cref="IPoolable"/>.
    /// Resets transform, <see cref="SpriteRenderer"/>, optional <see cref="ParticleSystem"/>, and optional <see cref="TrailRenderer"/>
    /// deterministically on acquire and release.
    /// </summary>
    /// <example>
    /// <code>
    /// if (poolService.TryAcquireVfx(hitPos, out PoolHandle handle, out PooledVfx vfx))
    /// {
    ///     // Play effect; release when complete or let FIFO recycle handle 40-slot exhaustion.
    ///     poolService.Release(handle);
    /// }
    /// </code>
    /// </example>
    public sealed class PooledVfx : MonoBehaviour, IPoolable
    {
        /// <summary>Default floating damage text lifetime in seconds (<c>0.40s</c>).</summary>
        public const float DefaultDamageTextDuration = 0.40f;

        [Header("Default Presentation")]
        [SerializeField]
        private Material defaultMaterial;

        [SerializeField]
        private Sprite defaultSprite;

        [Header("Cached Components (Auto-Resolved if Unassigned)")]
        [SerializeField]
        private SpriteRenderer spriteRenderer;

        [SerializeField]
        private ParticleSystem cachedParticleSystem;

        [SerializeField]
        private TrailRenderer trailRenderer;

        private bool isPooled = true;
        private uint generationId;
        private bool componentsCached;
        private int damageAmount;
        private float remainingLifetime;
        private float configuredDuration;
        private bool isDamagePopup;

        /// <inheritdoc />
        public uint GenerationId => generationId;

        /// <inheritdoc />
        public bool IsPooled => isPooled;

        /// <summary>Numeric damage payload configured for this VFX instance (<c>0</c> when unassigned).</summary>
        public int DamageAmount => damageAmount;

        /// <summary>Remaining active lifetime in seconds before automatic pool release.</summary>
        public float RemainingLifetime => remainingLifetime;

        /// <summary>Configured initial lifetime duration in seconds for the current checkout.</summary>
        public float ConfiguredDuration => configuredDuration;

        /// <summary>Whether this VFX checkout was configured as a numeric damage text popup.</summary>
        public bool IsDamagePopup => isDamagePopup;

        /// <summary>Whether this VFX instance has expired or is currently pooled.</summary>
        public bool IsExpired => isPooled || remainingLifetime <= 0f;

        /// <summary>Cached baseline material restored on acquire and release.</summary>
        public Material DefaultMaterial => defaultMaterial;

        /// <summary>Cached baseline sprite restored on acquire and release.</summary>
        public Sprite DefaultSprite => defaultSprite;

        /// <summary>Cached <see cref="SpriteRenderer"/> component, if present.</summary>
        public SpriteRenderer SpriteRenderer => spriteRenderer;

        /// <summary>Cached optional <see cref="ParticleSystem"/> component, if present.</summary>
        public ParticleSystem CachedParticleSystem => cachedParticleSystem;

        /// <summary>Cached optional <see cref="TrailRenderer"/> component, if present.</summary>
        public TrailRenderer TrailRenderer => trailRenderer;

        private void Awake()
        {
            CacheComponents();
        }

        /// <summary>
        /// Resolves and caches presentation and particle components. Safe to call multiple times.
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

            if (cachedParticleSystem == null)
            {
                cachedParticleSystem = GetComponent<ParticleSystem>();
            }

            if (trailRenderer == null)
            {
                trailRenderer = GetComponent<TrailRenderer>();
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

            componentsCached = true;
        }

        /// <summary>
        /// Configures this VFX slot with a numeric damage popup payload and active lifetime
        /// without allocating strings or heap memory.
        /// </summary>
        /// <param name="damageAmount">Computed integer damage value to represent.</param>
        /// <param name="duration">Popup lifetime in seconds (default <c>0.40s</c>).</param>
        public void ConfigureDamagePopup(int damageAmount, float duration = DefaultDamageTextDuration)
        {
            CacheComponents();

            float safeDuration = !float.IsNaN(duration) && !float.IsInfinity(duration) && duration >= 0f
                ? duration
                : DefaultDamageTextDuration;

            this.damageAmount = damageAmount > 0 ? damageAmount : 0;
            configuredDuration = safeDuration;
            remainingLifetime = safeDuration;
            isDamagePopup = true;
        }

        /// <summary>
        /// Advances the active VFX lifetime by <paramref name="dt"/> seconds with zero heap allocations.
        /// </summary>
        /// <param name="dt">Elapsed frame delta time in seconds.</param>
        /// <returns><c>true</c> if the VFX lifetime has expired (<see cref="RemainingLifetime"/> &lt;= 0) or is pooled; otherwise <c>false</c>.</returns>
        public bool StepLifetime(float dt)
        {
            if (isPooled)
            {
                return true;
            }

            if (!float.IsNaN(dt) && !float.IsInfinity(dt) && dt > 0f && remainingLifetime > 0f)
            {
                remainingLifetime -= dt;
                if (remainingLifetime <= 0.0001f)
                {
                    remainingLifetime = 0f;
                }
            }

            return remainingLifetime <= 0f;
        }

        /// <inheritdoc />
        public void OnAcquire()
        {
            CacheComponents();
            generationId = generationId == uint.MaxValue ? 1u : generationId + 1u;
            isPooled = false;
            ResetRuntimeState(active: true);
        }

        /// <inheritdoc />
        public void OnRelease()
        {
            CacheComponents();
            isPooled = true;
            ResetRuntimeState(active: false);
        }

        private void ResetRuntimeState(bool active)
        {
            transform.position = Vector3.zero;
            transform.rotation = Quaternion.identity;
            transform.localScale = Vector3.one;

            damageAmount = 0;
            remainingLifetime = 0f;
            configuredDuration = 0f;
            isDamagePopup = false;

            if (spriteRenderer != null)
            {
                spriteRenderer.sprite = defaultSprite;
                spriteRenderer.color = Color.white;
                spriteRenderer.flipX = false;
                spriteRenderer.sharedMaterial = defaultMaterial;
                spriteRenderer.enabled = active;
            }

            if (cachedParticleSystem != null)
            {
                if (active)
                {
                    cachedParticleSystem.Clear(true);
                    cachedParticleSystem.Play(true);
                }
                else
                {
                    cachedParticleSystem.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                }
            }

            if (trailRenderer != null)
            {
                trailRenderer.Clear();
                trailRenderer.enabled = active;
            }
        }
    }
}
