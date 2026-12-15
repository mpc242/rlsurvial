using LastSpark.Foundation.Movement;
using UnityEngine;
using UnityEngine.UIElements;

namespace LastSpark.Presentation.Hud
{
    /// <summary>
    /// Synchronizes UI Toolkit's <c>#safe-frame-16x9</c> container inside <c>1280x720</c>
    /// <see cref="PanelScreenMatchMode.Expand"/> <see cref="PanelSettings"/> with the main camera's
    /// centered <c>16:9</c> <see cref="Camera.rect"/> (<c>Story 8-3</c>, <c>TR-ui-001</c>, <c>ADR-0004</c>).
    /// Zero per-frame layout churn: updates only when resolved panel bounds change.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SafeFrame16x9Controller : MonoBehaviour
    {
        /// <summary>Target reference aspect ratio (<c>16:9</c>).</summary>
        public const float TargetAspectRatio = PixelCameraFollow.TargetAspectRatio;

        /// <summary>Reference canvas width (<c>1280</c> px).</summary>
        public const float ReferenceWidth = 1280f;

        /// <summary>Reference canvas height (<c>720</c> px).</summary>
        public const float ReferenceHeight = 720f;

        [Header("Dependencies")]
        [SerializeField]
        private UIDocument uiDocument;

        [SerializeField]
        private PixelCameraFollow cameraFollow;

        private VisualElement boundRoot;
        private VisualElement safeFrameElement;
        private bool geometryRegistered;

        private float lastPanelWidth = -1f;
        private float lastPanelHeight = -1f;
        private Vector2 currentSafeFrameSize = new Vector2(ReferenceWidth, ReferenceHeight);

        /// <summary>Last computed pixel dimensions inside <see cref="PanelSettings"/> space for <c>#safe-frame-16x9</c>.</summary>
        public Vector2 CurrentSafeFrameSize => currentSafeFrameSize;

        /// <summary>Bound <c>#safe-frame-16x9</c> element, if present.</summary>
        public VisualElement SafeFrameElement => safeFrameElement;

        private void Awake()
        {
            if (uiDocument == null)
            {
                uiDocument = GetComponent<UIDocument>();
            }

            if (cameraFollow == null)
            {
                cameraFollow = FindAnyObjectByType<PixelCameraFollow>();
            }
        }

        private void OnEnable()
        {
            if (uiDocument == null)
            {
                uiDocument = GetComponent<UIDocument>();
            }

            BindDocumentRoot();
        }

        private void OnDisable()
        {
            UnbindDocumentRoot();
        }

        /// <summary>
        /// Programmatic injection for PlayMode tests or dynamic bootstrappers.
        /// </summary>
        public void Configure(UIDocument document, PixelCameraFollow follow = null)
        {
            uiDocument = document;
            if (follow != null)
            {
                cameraFollow = follow;
            }

            if (isActiveAndEnabled)
            {
                BindDocumentRoot();
            }
        }

        /// <summary>
        /// Computes exact centered <c>16:9</c> dimensions inside a <see cref="PanelScreenMatchMode.Expand"/>
        /// panel of size <paramref name="panelWidth"/> by <paramref name="panelHeight"/>.
        /// </summary>
        public static Vector2 ComputeSafeFrameSize(float panelWidth, float panelHeight)
        {
            if (float.IsNaN(panelWidth) || float.IsInfinity(panelWidth) || panelWidth <= 0f ||
                float.IsNaN(panelHeight) || float.IsInfinity(panelHeight) || panelHeight <= 0f)
            {
                return new Vector2(ReferenceWidth, ReferenceHeight);
            }

            float panelAspect = panelWidth / panelHeight;
            if (panelAspect >= TargetAspectRatio)
            {
                float height = panelHeight;
                float width = height * TargetAspectRatio;
                return new Vector2(width, height);
            }

            float clampedWidth = panelWidth;
            float clampedHeight = clampedWidth / TargetAspectRatio;
            return new Vector2(clampedWidth, clampedHeight);
        }

        /// <summary>
        /// Immediately applies safe-frame sizing for explicit panel dimensions (used in layout verification tests).
        /// </summary>
        public void ApplyPanelDimensions(float panelWidth, float panelHeight)
        {
            if (Mathf.Approximately(panelWidth, lastPanelWidth) &&
                Mathf.Approximately(panelHeight, lastPanelHeight))
            {
                return;
            }

            lastPanelWidth = panelWidth;
            lastPanelHeight = panelHeight;
            currentSafeFrameSize = ComputeSafeFrameSize(panelWidth, panelHeight);

            if (safeFrameElement != null)
            {
                safeFrameElement.style.width = currentSafeFrameSize.x;
                safeFrameElement.style.height = currentSafeFrameSize.y;
            }

            if (Screen.width > 0 && Screen.height > 0)
            {
                cameraFollow?.UpdateViewportRect(Screen.width, Screen.height);
            }
        }

        private void BindDocumentRoot()
        {
            UnbindDocumentRoot();
            if (uiDocument == null || uiDocument.rootVisualElement == null)
            {
                return;
            }

            boundRoot = uiDocument.rootVisualElement;
            boundRoot.pickingMode = PickingMode.Ignore;
            VisualElement rootViewport = boundRoot.Q<VisualElement>("root-viewport");
            if (rootViewport != null)
            {
                rootViewport.pickingMode = PickingMode.Ignore;
            }

            safeFrameElement = boundRoot.Q<VisualElement>("safe-frame-16x9");
            if (safeFrameElement != null)
            {
                safeFrameElement.pickingMode = PickingMode.Ignore;
            }

            if (!geometryRegistered)
            {
                boundRoot.RegisterCallback<GeometryChangedEvent>(HandleRootGeometryChanged);
                geometryRegistered = true;
            }

            lastPanelWidth = -1f;
            lastPanelHeight = -1f;
            float w = boundRoot.resolvedStyle.width;
            float h = boundRoot.resolvedStyle.height;
            if (w > 1f && h > 1f)
            {
                ApplyPanelDimensions(w, h);
            }
            else
            {
                ApplyPanelDimensions(ReferenceWidth, ReferenceHeight);
            }
        }

        private void UnbindDocumentRoot()
        {
            if (boundRoot != null && geometryRegistered)
            {
                boundRoot.UnregisterCallback<GeometryChangedEvent>(HandleRootGeometryChanged);
                geometryRegistered = false;
            }

            boundRoot = null;
            safeFrameElement = null;
        }

        private void HandleRootGeometryChanged(GeometryChangedEvent evt)
        {
            ApplyPanelDimensions(evt.newRect.width, evt.newRect.height);
        }
    }
}
