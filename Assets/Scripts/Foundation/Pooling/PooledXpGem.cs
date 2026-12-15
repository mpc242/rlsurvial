using UnityEngine;

namespace LastSpark.Foundation.Pooling
{
    /// <summary>
    /// Pooled XP Soul Gem component implementing <see cref="IPoolable"/> and merge cap enforcement (<see cref="MaxGemXpCap"/> = 9999).
    /// Intentionally carries zero <see cref="Rigidbody2D"/>, zero <see cref="Collider2D"/>, and zero <c>Light2D</c> components
    /// to avoid Box2D broadphase churn and URP 2D light limits on WebGL.
    /// </summary>
    /// <example>
    /// <code>
    /// PooledXpGem gem = poolService.SpawnOrMergeGem(killPos, incomingXp: 25, out int overflowXp);
    /// if (overflowXp &gt; 0)
    /// {
    ///     // Grant overflowXp directly when all 80 gems are saturated at 9999 XP.
    /// }
    /// </code>
    /// </example>
    public sealed class PooledXpGem : MonoBehaviour, IPoolable
    {
        /// <summary>Maximum XP value a single merged XP Soul Gem may store.</summary>
        public const int MaxGemXpCap = PoolConfigSO.DefaultMaxGemXpCap;

        /// <summary>XP threshold at or above which a gem swaps to <see cref="LargeTierSprite"/>.</summary>
        public const int LargeTierXpThreshold = 10;

        [Header("Default Presentation")]
        [SerializeField]
        private Material defaultMaterial;

        [SerializeField]
        private Sprite defaultSprite;

        [SerializeField]
        private Sprite smallTierSprite;

        [SerializeField]
        private Sprite largeTierSprite;

        [Header("Cached Components (Auto-Resolved if Unassigned)")]
        [SerializeField]
        private SpriteRenderer spriteRenderer;

        private int xpAmount;
        private bool isPooled = true;
        private bool isAttracted;
        private float pullElapsedTime;
        private uint generationId;
        private bool componentsCached;

        /// <inheritdoc />
        public uint GenerationId => generationId;

        /// <inheritdoc />
        public bool IsPooled => isPooled;

        /// <summary>Current accumulated XP stored on this gem (clamped to <c>[0, MaxGemXpCap]</c>).</summary>
        public int XpAmount => xpAmount;

        /// <summary>True when <see cref="XpAmount"/> &gt;= <see cref="LargeTierXpThreshold"/> (<c>10</c> XP).</summary>
        public bool IsLargeTier => xpAmount >= LargeTierXpThreshold;

        /// <summary>True once this gem has entered the player magnet radius and begun accelerating toward the player.</summary>
        public bool IsAttracted => isAttracted;

        /// <summary>Elapsed attraction duration in seconds since magnet lock-on.</summary>
        public float PullElapsedTime => pullElapsedTime;

        /// <summary>Cached baseline material restored on acquire and release.</summary>
        public Material DefaultMaterial => defaultMaterial;

        /// <summary>Cached baseline sprite restored on acquire and release.</summary>
        public Sprite DefaultSprite => defaultSprite;

        /// <summary>Sprite displayed while <see cref="XpAmount"/> &lt; <see cref="LargeTierXpThreshold"/>.</summary>
        public Sprite SmallTierSprite => smallTierSprite != null ? smallTierSprite : defaultSprite;

        /// <summary>Sprite displayed while <see cref="XpAmount"/> &gt;= <see cref="LargeTierXpThreshold"/>.</summary>
        public Sprite LargeTierSprite => largeTierSprite != null ? largeTierSprite : SmallTierSprite;

        /// <summary>Cached <see cref="SpriteRenderer"/> component, if present.</summary>
        public SpriteRenderer SpriteRenderer => spriteRenderer;

        private void Awake()
        {
            CacheComponents();
        }

        /// <summary>
        /// Resolves and caches presentation components. Safe to call multiple times in EditMode or PlayMode.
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
        /// Assigns the 2-tier sprites for normal (&lt; 10 XP) and merged/Elite (&gt;= 10 XP) gems without Light2D.
        /// </summary>
        /// <param name="smallSprite">Sprite used when XP &lt; 10.</param>
        /// <param name="largeSprite">Sprite used when XP &gt;= 10.</param>
        public void ConfigureTierSprites(Sprite smallSprite, Sprite largeSprite)
        {
            CacheComponents();
            smallTierSprite = smallSprite;
            largeTierSprite = largeSprite;

            if (smallSprite != null)
            {
                defaultSprite = smallSprite;
            }

            if (!isPooled)
            {
                RefreshTierSprite();
            }
        }

        /// <summary>
        /// Transitions this gem into the <c>Attracted</c> state for magnet pull acceleration.
        /// Safe to call repeatedly; latches attraction until pooled.
        /// </summary>
        public void BeginAttraction()
        {
            if (isAttracted)
            {
                return;
            }

            isAttracted = true;
            pullElapsedTime = 0f;
        }

        /// <summary>
        /// Advances elapsed pull duration in seconds while <see cref="IsAttracted"/> is true.
        /// </summary>
        /// <param name="dt">Positive clamped simulation delta time in seconds.</param>
        public void AdvancePullElapsed(float dt)
        {
            if (!isAttracted || dt <= 0f)
            {
                return;
            }

            pullElapsedTime += dt;
        }

        /// <summary>
        /// Updates <see cref="SpriteRenderer.sprite"/> based on <see cref="LargeTierXpThreshold"/> (&lt; 10 vs &gt;= 10 XP).
        /// </summary>
        public void RefreshTierSprite()
        {
            CacheComponents();
            if (spriteRenderer == null)
            {
                return;
            }

            Sprite target = xpAmount >= LargeTierXpThreshold
                ? (largeTierSprite != null ? largeTierSprite : (smallTierSprite != null ? smallTierSprite : defaultSprite))
                : (smallTierSprite != null ? smallTierSprite : defaultSprite);

            spriteRenderer.sprite = target;
        }

        /// <summary>
        /// Sets the stored XP amount clamped to <c>[0, maxCap]</c> and updates the 2-tier gem sprite.
        /// </summary>
        /// <param name="amount">XP amount to assign.</param>
        /// <param name="maxCap">Maximum allowed XP cap for this gem.</param>
        public void SetXpAmount(int amount, int maxCap = MaxGemXpCap)
        {
            int effectiveCap = Mathf.Max(1, maxCap);
            xpAmount = Mathf.Clamp(amount, 0, effectiveCap);
            RefreshTierSprite();
        }

        /// <summary>
        /// Merges up to <paramref name="incomingXp"/> into this gem without exceeding <paramref name="maxCap"/>
        /// and refreshes the 2-tier sprite if the merged XP crosses <see cref="LargeTierXpThreshold"/>.
        /// </summary>
        /// <param name="incomingXp">Positive incoming XP amount to merge.</param>
        /// <param name="maxCap">Maximum allowed XP cap for this gem.</param>
        /// <returns>The actual amount of XP absorbed by this gem.</returns>
        public int TryAddXp(int incomingXp, int maxCap = MaxGemXpCap)
        {
            if (incomingXp <= 0)
            {
                return 0;
            }

            int effectiveCap = Mathf.Max(1, maxCap);
            int headroom = Mathf.Max(0, effectiveCap - xpAmount);
            int added = Mathf.Min(incomingXp, headroom);
            xpAmount += added;
            RefreshTierSprite();
            return added;
        }

        /// <inheritdoc />
        public void OnAcquire()
        {
            CacheComponents();
            generationId = generationId == uint.MaxValue ? 1u : generationId + 1u;
            isPooled = false;
            xpAmount = 0;
            isAttracted = false;
            pullElapsedTime = 0f;
            ResetVisualState(enableRenderer: true);
        }

        /// <inheritdoc />
        public void OnRelease()
        {
            CacheComponents();
            isPooled = true;
            xpAmount = 0;
            isAttracted = false;
            pullElapsedTime = 0f;
            ResetVisualState(enableRenderer: false);
        }

        private void ResetVisualState(bool enableRenderer)
        {
            transform.position = Vector3.zero;
            transform.rotation = Quaternion.identity;
            transform.localScale = Vector3.one;

            if (spriteRenderer != null)
            {
                spriteRenderer.sprite = defaultSprite;
                spriteRenderer.color = Color.white;
                spriteRenderer.flipX = false;
                spriteRenderer.sharedMaterial = defaultMaterial;
                spriteRenderer.enabled = enableRenderer;
            }
        }
    }
}
