using LastSpark.Core.Lifecycle;
using LastSpark.Foundation.Events;
using UnityEngine;

namespace LastSpark.Feature.WaveAi
{
    /// <summary>
    /// Renders the Boss <c>1.0s [!]</c> AoE telegraph warning via pooled/pre-created sprite children:
    /// an outer dashed crimson (<c>#E63946</c>) blast boundary, an inward-shrinking dashed countdown ring,
    /// and a pulsing centered <c>[!]</c> icon, allocating <c>0 B/frame</c>, adding <c>0</c> <c>Light2D</c>,
    /// and using only shared materials (<c>Story 7-3</c>, <c>TR-wave-ai-002</c>, <c>ADR-0004</c>).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BossTelegraphVisual : MonoBehaviour, IRunLifecycleResettable
    {
        private static readonly Color OuterRingTint = new Color(0.902f, 0.224f, 0.275f, 0.72f); // #E63946
        private static readonly Color InnerRingTint = new Color(0.902f, 0.224f, 0.275f, 0.98f); // #E63946
        private static readonly Color ShadowOuterTint = new Color(0.616f, 0.306f, 0.867f, 0.72f); // #9D4EDD
        private static readonly Color ShadowInnerTint = new Color(0.960f, 0.250f, 0.450f, 0.98f);
        private static readonly Color AlertTint = Color.white;

        [Header("Telegraph Sprites & Shared Material")]
        [SerializeField]
        private Sprite dashedRingSprite;

        [SerializeField]
        private Sprite alertMarkerSprite;

        [SerializeField]
        private Material sharedUnlitMaterial;

        [Header("Lifecycle")]
        [SerializeField]
        private RunLifecycleController runLifecycleController;

        private SpriteRenderer outerRingRenderer;
        private SpriteRenderer shrinkingRingRenderer;
        private SpriteRenderer alertMarkerRenderer;
        private Transform visualRoot;

        private SpriteRenderer shadowOuterRingRenderer;
        private SpriteRenderer shadowShrinkingRingRenderer;
        private SpriteRenderer shadowAlertMarkerRenderer;
        private Transform shadowVisualRoot;

        private RunLifecycleController registeredLifecycleController;
        private bool renderersReady;
        private bool listenToEventBus = true;
        private bool isSubscribed;
        private bool isShowing;
        private bool isShadowHazardShowing;

        /// <summary>Whether the Boss <c>[!]</c> AoE telegraph visual is currently visible.</summary>
        public bool IsShowing => isShowing;

        /// <summary>Whether the anti-camping Shadow Hazard <c>[!]</c> telegraph visual is currently visible.</summary>
        public bool IsShadowHazardShowing => isShadowHazardShowing;

        /// <summary>Outer blast perimeter dashed ring renderer.</summary>
        public SpriteRenderer OuterRingRenderer => outerRingRenderer;

        /// <summary>Inward-shrinking countdown dashed ring renderer.</summary>
        public SpriteRenderer ShrinkingRingRenderer => shrinkingRingRenderer;

        /// <summary>Centered <c>[!]</c> warning marker renderer.</summary>
        public SpriteRenderer AlertMarkerRenderer => alertMarkerRenderer;

        /// <summary>Configured dashed ring sprite asset.</summary>
        public Sprite DashedRingSprite => dashedRingSprite;

        /// <summary>Configured center <c>[!]</c> icon sprite asset.</summary>
        public Sprite AlertMarkerSprite => alertMarkerSprite;

        /// <summary>Configured shared unlit material (never runtime-cloned).</summary>
        public Material SharedUnlitMaterial => sharedUnlitMaterial;

        private void Awake()
        {
            EnsureRenderersCreated();
            ResolveLifecycleController();
            HideVisuals();
        }

        private void OnEnable()
        {
            EnsureRenderersCreated();
            ResolveLifecycleController();
            if (listenToEventBus)
            {
                Subscribe();
            }
        }

        private void OnDisable()
        {
            Unsubscribe();
            HideVisuals();
            HideShadowHazardVisuals();
        }

        private void OnDestroy()
        {
            Unsubscribe();
            if (registeredLifecycleController != null)
            {
                registeredLifecycleController.UnregisterResettable(this);
                registeredLifecycleController = null;
            }
        }

        /// <summary>
        /// Programmatic dependency injection for headless tests or dynamic setups.
        /// </summary>
        public void Configure(
            Sprite ringSprite,
            Sprite alertSprite,
            Material unlitMaterial,
            RunLifecycleController lifecycle = null)
        {
            dashedRingSprite = ringSprite;
            alertMarkerSprite = alertSprite;
            sharedUnlitMaterial = unlitMaterial;
            if (lifecycle != null)
            {
                runLifecycleController = lifecycle;
            }

            EnsureRenderersCreated();
            ApplySpriteAssets();
            ResolveLifecycleController();
            if (listenToEventBus && isActiveAndEnabled)
            {
                Subscribe();
            }
            HideVisuals();
        }

        /// <summary>
        /// Controls whether this instance subscribes to <see cref="GameEventBus.OnBossTelegraphChanged"/>
        /// (disabled on showcase helpers so they never intercept live Boss gameplay telegraphs).
        /// </summary>
        public void SetEventBusListening(bool enabled)
        {
            listenToEventBus = enabled;
            if (!enabled)
            {
                Unsubscribe();
            }
            else if (isActiveAndEnabled)
            {
                Subscribe();
            }
        }

        /// <summary>
        /// Updates the visual state directly for deterministic tests or showcases without waiting for scene events.
        /// </summary>
        public void ApplyTelegraphState(BossTelegraphStateEvent evt)
        {
            EnsureRenderersCreated();
            if (!evt.IsActive)
            {
                HideVisuals();
                return;
            }

            isShowing = true;
            if (visualRoot != null)
            {
                visualRoot.position = new Vector3(evt.Center.x, evt.Center.y, 0f);
                visualRoot.gameObject.SetActive(true);
            }

            float radius = Mathf.Max(0.25f, evt.Radius);
            float spriteWorldWidth = (dashedRingSprite != null && dashedRingSprite.bounds.size.x > 0.001f)
                ? dashedRingSprite.bounds.size.x
                : 4.0f;
            float outerScale = (radius * 2.0f) / spriteWorldWidth;
            float progress = Mathf.Clamp01(evt.Progress01);
            float innerScale = outerScale * Mathf.Lerp(1.0f, 0.25f, progress);

            if (outerRingRenderer != null)
            {
                outerRingRenderer.transform.localScale = new Vector3(outerScale, outerScale, 1f);
                outerRingRenderer.color = OuterRingTint;
                outerRingRenderer.enabled = true;
            }

            if (shrinkingRingRenderer != null)
            {
                shrinkingRingRenderer.transform.localScale = new Vector3(innerScale, innerScale, 1f);
                shrinkingRingRenderer.color = InnerRingTint;
                shrinkingRingRenderer.enabled = true;
            }

            if (alertMarkerRenderer != null)
            {
                float pulse = 1.0f + 0.16f * Mathf.Abs(Mathf.Sin(progress * Mathf.PI * 3.0f));
                alertMarkerRenderer.transform.localScale = new Vector3(pulse, pulse, 1f);
                alertMarkerRenderer.color = AlertTint;
                alertMarkerRenderer.enabled = true;
            }
        }

        /// <inheritdoc />
        public void OnRunReset()
        {
            HideVisuals();
            HideShadowHazardVisuals();
        }

        /// <summary>Updates the anti-camping Shadow Hazard visual directly.</summary>
        public void ApplyShadowHazardState(ShadowHazardStateEvent evt)
        {
            EnsureRenderersCreated();
            if (!evt.IsActive)
            {
                HideShadowHazardVisuals();
                return;
            }

            isShadowHazardShowing = true;
            if (shadowVisualRoot != null)
            {
                shadowVisualRoot.position = new Vector3(evt.Center.x, evt.Center.y, 0f);
                shadowVisualRoot.gameObject.SetActive(true);
            }

            float radius = Mathf.Max(0.25f, evt.Radius);
            float spriteWorldWidth = (dashedRingSprite != null && dashedRingSprite.bounds.size.x > 0.001f)
                ? dashedRingSprite.bounds.size.x
                : 4.0f;
            float outerScale = (radius * 2.0f) / spriteWorldWidth;
            float progress = Mathf.Clamp01(evt.Progress01);
            float innerScale = outerScale * Mathf.Lerp(1.0f, 0.22f, progress);

            if (shadowOuterRingRenderer != null)
            {
                shadowOuterRingRenderer.transform.localScale = new Vector3(outerScale, outerScale, 1f);
                shadowOuterRingRenderer.color = ShadowOuterTint;
                shadowOuterRingRenderer.enabled = true;
            }

            if (shadowShrinkingRingRenderer != null)
            {
                shadowShrinkingRingRenderer.transform.localScale = new Vector3(innerScale, innerScale, 1f);
                shadowShrinkingRingRenderer.color = ShadowInnerTint;
                shadowShrinkingRingRenderer.enabled = true;
            }

            if (shadowAlertMarkerRenderer != null)
            {
                float pulse = 0.85f + 0.14f * Mathf.Abs(Mathf.Sin(progress * Mathf.PI * 3.0f));
                shadowAlertMarkerRenderer.transform.localScale = new Vector3(pulse, pulse, 1f);
                shadowAlertMarkerRenderer.color = AlertTint;
                shadowAlertMarkerRenderer.enabled = true;
            }
        }

        private void EnsureRenderersCreated()
        {
            if (renderersReady &&
                visualRoot != null &&
                outerRingRenderer != null &&
                shrinkingRingRenderer != null &&
                alertMarkerRenderer != null &&
                shadowVisualRoot != null)
            {
                return;
            }

            if (visualRoot == null)
            {
                Transform existing = transform.Find("BossTelegraphVisualRoot");
                if (existing != null)
                {
                    visualRoot = existing;
                }
                else
                {
                    var rootGo = new GameObject("BossTelegraphVisualRoot");
                    rootGo.transform.SetParent(transform, false);
                    visualRoot = rootGo.transform;
                }
            }

            outerRingRenderer = EnsureChildRenderer(visualRoot, "OuterBoundaryRing", sortingOrder: 3);
            shrinkingRingRenderer = EnsureChildRenderer(visualRoot, "ShrinkingTelegraphRing", sortingOrder: 4);
            alertMarkerRenderer = EnsureChildRenderer(visualRoot, "CenterAlertMarker", sortingOrder: 9);

            if (shadowVisualRoot == null)
            {
                Transform existingShadow = transform.Find("ShadowHazardVisualRoot");
                if (existingShadow != null)
                {
                    shadowVisualRoot = existingShadow;
                }
                else
                {
                    var shadowGo = new GameObject("ShadowHazardVisualRoot");
                    shadowGo.transform.SetParent(transform, false);
                    shadowVisualRoot = shadowGo.transform;
                }
            }

            shadowOuterRingRenderer = EnsureChildRenderer(shadowVisualRoot, "ShadowOuterRing", sortingOrder: 2);
            shadowShrinkingRingRenderer = EnsureChildRenderer(shadowVisualRoot, "ShadowShrinkingRing", sortingOrder: 3);
            shadowAlertMarkerRenderer = EnsureChildRenderer(shadowVisualRoot, "ShadowAlertMarker", sortingOrder: 9);
            renderersReady = true;

            ApplySpriteAssets();
        }

        private SpriteRenderer EnsureChildRenderer(Transform parent, string childName, int sortingOrder)
        {
            Transform child = parent.Find(childName);
            GameObject childGo = child != null ? child.gameObject : new GameObject(childName);
            if (child == null)
            {
                childGo.transform.SetParent(parent, false);
            }

            if (!childGo.TryGetComponent(out SpriteRenderer renderer))
            {
                renderer = childGo.AddComponent<SpriteRenderer>();
            }

            renderer.sortingOrder = sortingOrder;
            return renderer;
        }

        private void ApplySpriteAssets()
        {
            ApplySpriteAndMat(outerRingRenderer, dashedRingSprite);
            ApplySpriteAndMat(shrinkingRingRenderer, dashedRingSprite);
            ApplySpriteAndMat(alertMarkerRenderer, alertMarkerSprite);
            ApplySpriteAndMat(shadowOuterRingRenderer, dashedRingSprite);
            ApplySpriteAndMat(shadowShrinkingRingRenderer, dashedRingSprite);
            ApplySpriteAndMat(shadowAlertMarkerRenderer, alertMarkerSprite);
        }

        private void ApplySpriteAndMat(SpriteRenderer sr, Sprite sprite)
        {
            if (sr == null)
            {
                return;
            }

            sr.sprite = sprite;
            if (sharedUnlitMaterial != null)
            {
                sr.sharedMaterial = sharedUnlitMaterial;
            }
        }

        private void HideVisuals()
        {
            isShowing = false;
            if (outerRingRenderer != null)
            {
                outerRingRenderer.enabled = false;
            }

            if (shrinkingRingRenderer != null)
            {
                shrinkingRingRenderer.enabled = false;
            }

            if (alertMarkerRenderer != null)
            {
                alertMarkerRenderer.enabled = false;
            }

            if (visualRoot != null)
            {
                visualRoot.gameObject.SetActive(false);
            }
        }

        private void HideShadowHazardVisuals()
        {
            isShadowHazardShowing = false;
            if (shadowOuterRingRenderer != null)
            {
                shadowOuterRingRenderer.enabled = false;
            }

            if (shadowShrinkingRingRenderer != null)
            {
                shadowShrinkingRingRenderer.enabled = false;
            }

            if (shadowAlertMarkerRenderer != null)
            {
                shadowAlertMarkerRenderer.enabled = false;
            }

            if (shadowVisualRoot != null)
            {
                shadowVisualRoot.gameObject.SetActive(false);
            }
        }

        private void HandleBossTelegraphChanged(BossTelegraphStateEvent evt)
        {
            ApplyTelegraphState(evt);
        }

        private void HandleShadowHazardChanged(ShadowHazardStateEvent evt)
        {
            ApplyShadowHazardState(evt);
        }

        private void ResolveLifecycleController()
        {
            if (runLifecycleController == null)
            {
                runLifecycleController = FindAnyObjectByType<RunLifecycleController>();
            }

            if (runLifecycleController != null && registeredLifecycleController != runLifecycleController)
            {
                if (registeredLifecycleController != null)
                {
                    registeredLifecycleController.UnregisterResettable(this);
                }

                runLifecycleController.RegisterResettable(this);
                registeredLifecycleController = runLifecycleController;
            }
        }

        private void Subscribe()
        {
            if (isSubscribed)
            {
                return;
            }

            GameEventBus.OnBossTelegraphChanged += HandleBossTelegraphChanged;
            GameEventBus.OnShadowHazardChanged += HandleShadowHazardChanged;
            isSubscribed = true;
        }

        private void Unsubscribe()
        {
            if (!isSubscribed)
            {
                return;
            }

            GameEventBus.OnBossTelegraphChanged -= HandleBossTelegraphChanged;
            GameEventBus.OnShadowHazardChanged -= HandleShadowHazardChanged;
            isSubscribed = false;
        }
    }
}
