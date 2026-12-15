using LastSpark.Foundation.Pooling;
using UnityEngine;

namespace LastSpark.Core.Health
{
    /// <summary>
    /// Lightweight zero-allocation preview showcase driving side-by-side comparison of a normal
    /// enemy <see cref="SpriteRenderer"/> and an SRP-Batcher <c>M_SpriteHitFlash</c> <see cref="SpriteRenderer"/>
    /// in <c>SampleScene.unity</c> (<c>TR-health-003</c>, <c>ADR-0004</c>).
    /// </summary>
    /// <remarks>
    /// Strictly swaps <see cref="Renderer.sharedMaterial"/> and never accesses <c>.material</c>
    /// or <c>MaterialPropertyBlock</c>.
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class HitFlashPreviewShowcase : MonoBehaviour
    {
        [Header("Preview Renderers")]
        [SerializeField]
        private SpriteRenderer normalBatRenderer;

        [SerializeField]
        private SpriteRenderer flashBatRenderer;

        [SerializeField]
        private SpriteRenderer damageMarkerRenderer;

        [Header("Shared Materials (ADR-0004)")]
        [SerializeField]
        private Material defaultMaterial;

        [SerializeField]
        private Material hitFlashMaterial;

        [Header("Playback Mode")]
        [SerializeField]
        private bool keepSteadyFlash = true;

        [SerializeField]
        private float flashDuration = PooledEnemy.DefaultHitFlashDuration;

        private float remainingFlashTimer;
        private bool isFlashActive;

        /// <summary>Normal baseline enemy preview renderer.</summary>
        public SpriteRenderer NormalBatRenderer => normalBatRenderer;

        /// <summary>Hit-flash enemy preview renderer.</summary>
        public SpriteRenderer FlashBatRenderer => flashBatRenderer;

        /// <summary>Optional pooled damage popup preview marker renderer.</summary>
        public SpriteRenderer DamageMarkerRenderer => damageMarkerRenderer;

        /// <summary>Baseline shared material restored when hit-flash is inactive.</summary>
        public Material DefaultMaterial => defaultMaterial;

        /// <summary>Shared SRP-Batcher hit-flash material (<c>M_SpriteHitFlash</c>).</summary>
        public Material HitFlashMaterial => hitFlashMaterial;

        /// <summary>Whether the showcase holds the <c>#FFFFFF</c> flash steadily for visual inspection.</summary>
        public bool KeepSteadyFlash => keepSteadyFlash;

        /// <summary>Whether the hit-flash material is currently active on <see cref="FlashBatRenderer"/>.</summary>
        public bool IsFlashActive => isFlashActive;

        private void Awake()
        {
            ApplyInitialState();
        }

        private void Update()
        {
            if (!keepSteadyFlash && isFlashActive)
            {
                StepShowcase(Time.deltaTime);
            }
        }

        /// <summary>
        /// Programmatically wires preview renderers and shared materials for scene generation or tests.
        /// </summary>
        /// <param name="normalRenderer">Normal enemy sprite renderer.</param>
        /// <param name="flashRenderer">Hit-flash enemy sprite renderer.</param>
        /// <param name="baselineMaterial">Default shared enemy material.</param>
        /// <param name="targetHitFlashMaterial">Shared <c>M_SpriteHitFlash</c> material.</param>
        /// <param name="damageRenderer">Optional floating damage popup preview renderer.</param>
        /// <param name="steadyFlash">Whether to hold the flash material active continuously.</param>
        public void Configure(
            SpriteRenderer normalRenderer,
            SpriteRenderer flashRenderer,
            Material baselineMaterial,
            Material targetHitFlashMaterial,
            SpriteRenderer damageRenderer = null,
            bool steadyFlash = true)
        {
            normalBatRenderer = normalRenderer;
            flashBatRenderer = flashRenderer;
            damageMarkerRenderer = damageRenderer;
            defaultMaterial = baselineMaterial;
            hitFlashMaterial = targetHitFlashMaterial;
            keepSteadyFlash = steadyFlash;

            ApplyInitialState();
        }

        /// <summary>
        /// Applies or restores the shared hit-flash material on <see cref="FlashBatRenderer"/>
        /// without allocating materials or using <c>MaterialPropertyBlock</c>.
        /// </summary>
        /// <param name="active">True to assign <see cref="HitFlashMaterial"/>; false to restore <see cref="DefaultMaterial"/>.</param>
        public void SetFlashActive(bool active)
        {
            isFlashActive = active && hitFlashMaterial != null;
            if (!isFlashActive)
            {
                remainingFlashTimer = 0f;
            }

            if (flashBatRenderer != null)
            {
                Material targetMaterial = isFlashActive ? hitFlashMaterial : defaultMaterial;
                if (targetMaterial != null)
                {
                    flashBatRenderer.sharedMaterial = targetMaterial;
                }
            }
        }

        /// <summary>
        /// Triggers a timed hit-flash pulse on <see cref="FlashBatRenderer"/> using <see cref="Renderer.sharedMaterial"/>.
        /// </summary>
        /// <param name="duration">Flash duration in seconds (default <c>0.08s</c>).</param>
        public void TriggerPulse(float duration = PooledEnemy.DefaultHitFlashDuration)
        {
            if (hitFlashMaterial == null)
            {
                SetFlashActive(false);
                return;
            }

            float safeDuration = !float.IsNaN(duration) && !float.IsInfinity(duration) && duration > 0f
                ? duration
                : PooledEnemy.DefaultHitFlashDuration;

            remainingFlashTimer = safeDuration;
            SetFlashActive(true);
        }

        /// <summary>
        /// Advances an active timed hit-flash pulse with a <c>0.05s</c> delta-time clamp and zero GC allocations.
        /// </summary>
        /// <param name="deltaTime">Elapsed frame delta time in seconds.</param>
        public void StepShowcase(float deltaTime)
        {
            if (!isFlashActive || float.IsNaN(deltaTime) || float.IsInfinity(deltaTime) || deltaTime <= 0f)
            {
                return;
            }

            float clampedDelta = Mathf.Min(deltaTime, HealthDamageService.MaxDeltaTime);
            remainingFlashTimer -= clampedDelta;
            if (remainingFlashTimer <= 0.0001f)
            {
                remainingFlashTimer = 0f;
                SetFlashActive(false);
            }
        }

        private void ApplyInitialState()
        {
            if (defaultMaterial == null && flashBatRenderer != null)
            {
                defaultMaterial = flashBatRenderer.sharedMaterial;
            }

            if (normalBatRenderer != null && defaultMaterial != null)
            {
                normalBatRenderer.sharedMaterial = defaultMaterial;
            }

            if (keepSteadyFlash)
            {
                SetFlashActive(true);
            }
            else if (flashDuration > 0f)
            {
                TriggerPulse(flashDuration);
            }
            else
            {
                SetFlashActive(false);
            }
        }
    }
}
