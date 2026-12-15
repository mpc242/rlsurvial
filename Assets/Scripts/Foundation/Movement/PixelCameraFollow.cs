using UnityEngine;

namespace LastSpark.Foundation.Movement
{
    /// <summary>
    /// Drives the sub-pixel smooth <c>16:9</c> orthographic camera follow in <see cref="LateUpdate"/> using
    /// frame-rate-independent exponential damping (<c>1 - exp(-k * dt)</c> with <c>dt &lt;= 0.05s</c>),
    /// clamps the camera center strictly inside the <c>48x32</c> arena bounds
    /// (<c>[-9.0, +9.0] x [-7.5625, +7.5625]</c>), applies Surge micro-pulse offsets strictly post-clamp,
    /// and maintains a centered <c>16:9</c> <see cref="Camera.rect"/> matching UI Toolkit's
    /// <c>#safe-frame-16x9</c> container per ADR-0004.
    /// </summary>
    /// <remarks>
    /// Omits Cinemachine and <c>PixelPerfectCamera</c> deliberately so sub-pixel smooth follow never
    /// jitter-snaps during diagonal kiting. All state is per-instance (zero mutable static fields)
    /// for Unity 6.6 skipped Domain Reload compatibility, and runtime ticks allocate zero heap memory.
    /// </remarks>
    /// <example>
    /// <code>
    /// var camGo = new GameObject("Main Camera");
    /// var cam = camGo.AddComponent&lt;Camera&gt;();
    /// var follow = camGo.AddComponent&lt;PixelCameraFollow&gt;();
    /// follow.Configure(playerTransform, cam, arenaBounds);
    /// follow.StepCameraFollow(0.016f);
    /// follow.UpdateViewportRect(1920, 900); // Exact centered 16:9 pillarbox
    /// </code>
    /// </example>
    public sealed class PixelCameraFollow : MonoBehaviour
    {
        /// <summary>Reference virtual pixel width for <c>16:9</c> sub-pixel framing (<c>480</c> px).</summary>
        public const int DefaultReferenceWidthPx = 480;

        /// <summary>Reference virtual pixel height for <c>16:9</c> sub-pixel framing (<c>270</c> px).</summary>
        public const int DefaultReferenceHeightPx = 270;

        /// <summary>Reference pixels-per-unit scale (<c>16</c> PPU).</summary>
        public const int DefaultPixelsPerUnit = 16;

        /// <summary>Locked target aspect ratio (<c>16:9</c>).</summary>
        public const float TargetAspectRatio = 16f / 9f;

        /// <summary>Default orthographic half-height (<c>270 / (2 * 16) = 8.4375</c> world units).</summary>
        public const float DefaultOrthographicSize = 8.4375f;

        /// <summary>Default exponential follow smoothing rate <c>k</c>.</summary>
        public const float DefaultFollowSmooth = 10f;

        /// <summary>Maximum allowed simulation delta time step in seconds (<c>0.05s</c>).</summary>
        public const float MaxDeltaTime = 0.05f;

        /// <summary>Default arena half-width in world units (<c>24.0</c> u).</summary>
        public const float DefaultArenaHalfWidth = 24f;

        /// <summary>Default arena half-height in world units (<c>16.0</c> u).</summary>
        public const float DefaultArenaHalfHeight = 16f;

        /// <summary>Maximum post-clamp Surge micro-pulse radius in world units per ADR-0004.</summary>
        public const float MaxVisualPulseRadius = 0.1f;

        /// <summary>Default camera Z coordinate for 2D orthographic rendering.</summary>
        public const float DefaultCameraZ = -10f;

        /// <summary>Deep midnight clear background color (<c>#0B0A12</c>) per ADR-0004.</summary>
        public static readonly Color DefaultBackgroundColor = new Color(11f / 255f, 10f / 255f, 18f / 255f, 1f);

        private const float AspectEpsilon = 0.0001f;

        [Header("Targets")]
        [SerializeField]
        private Camera targetCamera;

        [SerializeField]
        private Transform followTarget;

        [SerializeField]
        private ArenaBounds arenaBounds;

        [Header("Camera Framing")]
        [SerializeField]
        private float orthographicSize = DefaultOrthographicSize;

        [SerializeField]
        private float followSmooth = DefaultFollowSmooth;

        [SerializeField]
        private float arenaHalfWidth = DefaultArenaHalfWidth;

        [SerializeField]
        private float arenaHalfHeight = DefaultArenaHalfHeight;

        [SerializeField]
        private float cameraZ = DefaultCameraZ;

        private Vector2 clampedPosition;
        private Vector2 visualPulseOffset;
        private Color activeBackgroundColor = DefaultBackgroundColor;
        private int lastScreenWidth = -1;
        private int lastScreenHeight = -1;
        private Rect lastViewportRect = new Rect(0f, 0f, 1f, 1f);

        /// <summary>Managed orthographic <see cref="Camera"/> component.</summary>
        public Camera TargetCamera => targetCamera;

        /// <summary>World-space <see cref="Transform"/> tracked by the smooth camera follow.</summary>
        public Transform FollowTarget => followTarget;

        /// <summary>Optional <see cref="ArenaBounds"/> supplying playable half-extents.</summary>
        public ArenaBounds ArenaBounds => arenaBounds;

        /// <summary>Configured orthographic half-height in world units (<c>8.4375</c> by default).</summary>
        public float OrthographicSize => orthographicSize;

        /// <summary>Configured exponential damping rate <c>k</c> in <c>1 - exp(-k * dt)</c>.</summary>
        public float FollowSmooth => followSmooth;

        /// <summary>Configured arena half-width used to clamp horizontal camera bounds.</summary>
        public float ArenaHalfWidth => arenaHalfWidth;

        /// <summary>Configured arena half-height used to clamp vertical camera bounds.</summary>
        public float ArenaHalfHeight => arenaHalfHeight;

        /// <summary>Camera half-width at the locked <c>16:9</c> aspect ratio (<c>15.0</c> units at default size).</summary>
        public float CameraHalfWidth => GetSafeOrthographicSize() * TargetAspectRatio;

        /// <summary>Camera half-height in world units (<c>8.4375</c> units at default size).</summary>
        public float CameraHalfHeight => GetSafeOrthographicSize();

        /// <summary>Maximum allowed absolute camera center X (<c>9.0</c> units for a <c>48x32</c> arena).</summary>
        public float MaxClampX => Mathf.Max(0f, GetSafeArenaHalfWidth() - CameraHalfWidth);

        /// <summary>Maximum allowed absolute camera center Y (<c>7.5625</c> units for a <c>48x32</c> arena).</summary>
        public float MaxClampY => Mathf.Max(0f, GetSafeArenaHalfHeight() - CameraHalfHeight);

        /// <summary>Current clamped 2D camera center before post-clamp visual pulse offset.</summary>
        public Vector2 ClampedPosition => clampedPosition;

        /// <summary>Current post-clamp visual pulse offset (applied strictly after arena clamping).</summary>
        public Vector2 VisualPulseOffset => visualPulseOffset;

        /// <summary>Most recently computed <c>16:9</c> normalized <see cref="Camera.rect"/>.</summary>
        public Rect LastViewportRect => lastViewportRect;

        private void Awake()
        {
            EnsureCameraConfigured();
            clampedPosition = ClampToBounds(new Vector2(transform.position.x, transform.position.y));
            ApplyTransformPosition();
            UpdateViewportRect(Screen.width, Screen.height);
        }

        private void LateUpdate()
        {
            if (Screen.width != lastScreenWidth || Screen.height != lastScreenHeight)
            {
                UpdateViewportRect(Screen.width, Screen.height);
            }

            if (Time.timeScale <= 0f)
            {
                return;
            }

            EnsureCameraConfigured();
            StepCameraFollow(Time.deltaTime);
        }

        /// <summary>
        /// Programmatically wires the tracked target, optional <see cref="Camera"/>, and optional
        /// <see cref="ArenaBounds"/> for scene bootstrappers and tests, then configures camera defaults
        /// and <c>16:9</c> viewport framing.
        /// </summary>
        /// <param name="target">Transform to follow smoothly.</param>
        /// <param name="cameraComponent">Optional camera component on this object.</param>
        /// <param name="bounds">Optional arena bounds providing playable half-extents.</param>
        public void Configure(Transform target, Camera cameraComponent = null, ArenaBounds bounds = null)
        {
            followTarget = target;

            if (cameraComponent != null)
            {
                targetCamera = cameraComponent;
            }

            if (bounds != null)
            {
                arenaBounds = bounds;
                SetArenaHalfExtents(bounds.HalfWidth, bounds.HalfHeight);
            }

            EnsureCameraConfigured();
            clampedPosition = ClampToBounds(new Vector2(transform.position.x, transform.position.y));
            ApplyTransformPosition();
            UpdateViewportRect(Screen.width, Screen.height);
        }

        /// <summary>
        /// Sets the arena half-extents used to compute camera clamping bounds, sanitizing invalid values.
        /// </summary>
        /// <param name="halfWidth">Arena half-width in world units.</param>
        /// <param name="halfHeight">Arena half-height in world units.</param>
        public void SetArenaHalfExtents(float halfWidth, float halfHeight)
        {
            arenaHalfWidth = IsFinitePositive(halfWidth) ? halfWidth : DefaultArenaHalfWidth;
            arenaHalfHeight = IsFinitePositive(halfHeight) ? halfHeight : DefaultArenaHalfHeight;
            clampedPosition = ClampToBounds(clampedPosition);
            ApplyTransformPosition();
        }

        /// <summary>
        /// Sets the exponential follow smoothing rate <c>k</c>, clamping negative or non-finite inputs to <c>0</c>.
        /// </summary>
        /// <param name="smoothRate">Smoothing rate <c>k</c> in <c>1 - exp(-k * dt)</c>.</param>
        public void SetFollowSmooth(float smoothRate)
        {
            followSmooth = IsFinite(smoothRate) && smoothRate >= 0f ? smoothRate : DefaultFollowSmooth;
        }

        /// <summary>
        /// Sets a post-clamp visual pulse offset (for example Surge's <c>&lt;= 0.1u</c> <c>0.04s</c> micro-pulse)
        /// without mutating <see cref="ClampedPosition"/> or arena bounds clamping per ADR-0004.
        /// </summary>
        /// <param name="offset">Post-clamp visual offset in world units.</param>
        public void SetVisualPulseOffset(Vector2 offset)
        {
            visualPulseOffset = IsFinite(offset.x) && IsFinite(offset.y)
                ? Vector2.ClampMagnitude(offset, MaxVisualPulseRadius)
                : Vector2.zero;
            ApplyTransformPosition();
        }

        /// <summary>
        /// Immediately snaps <see cref="ClampedPosition"/> to the clamped <see cref="FollowTarget"/> position.
        /// </summary>
        public void SnapToTarget()
        {
            if (followTarget == null)
            {
                clampedPosition = ClampToBounds(clampedPosition);
            }
            else
            {
                Vector3 targetPos = followTarget.position;
                Vector2 target2D = IsFinite(targetPos.x) && IsFinite(targetPos.y)
                    ? new Vector2(targetPos.x, targetPos.y)
                    : clampedPosition;
                clampedPosition = ClampToBounds(target2D);
            }

            ApplyTransformPosition();
        }

        /// <summary>Updates the background color preserved across <see cref="EnsureCameraConfigured"/> calls.</summary>
        public void SetBackgroundColor(Color color)
        {
            activeBackgroundColor = color;
            if (targetCamera != null)
            {
                targetCamera.backgroundColor = color;
            }
        }

        /// <summary>
        /// Ensures the attached <see cref="Camera"/> uses orthographic projection with
        /// <see cref="DefaultOrthographicSize"/> (<c>8.4375</c>), <see cref="CameraClearFlags.SolidColor"/>,
        /// and <see cref="activeBackgroundColor"/> (default <c>#0B0A12</c>).
        /// </summary>
        public void EnsureCameraConfigured()
        {
            if (targetCamera == null)
            {
                TryGetComponent(out targetCamera);
            }

            if (arenaBounds != null)
            {
                arenaHalfWidth = IsFinitePositive(arenaBounds.HalfWidth)
                    ? arenaBounds.HalfWidth
                    : DefaultArenaHalfWidth;
                arenaHalfHeight = IsFinitePositive(arenaBounds.HalfHeight)
                    ? arenaBounds.HalfHeight
                    : DefaultArenaHalfHeight;
            }

            orthographicSize = GetSafeOrthographicSize();
            followSmooth = IsFinite(followSmooth) && followSmooth >= 0f ? followSmooth : DefaultFollowSmooth;
            cameraZ = GetSafeCameraZ();

            if (targetCamera != null)
            {
                targetCamera.orthographic = true;
                targetCamera.orthographicSize = orthographicSize;
                targetCamera.clearFlags = CameraClearFlags.SolidColor;
                targetCamera.backgroundColor = activeBackgroundColor;
            }
        }

        /// <summary>
        /// Advances smooth camera follow by <paramref name="rawDeltaTime"/> (clamped to <c>[0, 0.05s]</c>)
        /// using <c>alpha = 1 - exp(-k * dt)</c>, clamps strictly inside <c>[-MaxClampX, +MaxClampX] x [-MaxClampY, +MaxClampY]</c>,
        /// and applies any post-clamp <see cref="VisualPulseOffset"/> with zero heap allocations.
        /// </summary>
        /// <param name="rawDeltaTime">Unclamped frame delta time in seconds.</param>
        public void StepCameraFollow(float rawDeltaTime)
        {
            float dt = ClampDeltaTime(rawDeltaTime);

            Vector2 current2D = new Vector2(
                transform.position.x - visualPulseOffset.x,
                transform.position.y - visualPulseOffset.y);
            if (!IsFinite(current2D.x) || !IsFinite(current2D.y))
            {
                current2D = clampedPosition;
            }

            Vector2 next2D = current2D;
            if (followTarget != null && dt > 0f)
            {
                Vector3 targetPos = followTarget.position;
                if (IsFinite(targetPos.x) && IsFinite(targetPos.y))
                {
                    Vector2 target2D = new Vector2(targetPos.x, targetPos.y);
                    float smooth = IsFinite(followSmooth) && followSmooth >= 0f ? followSmooth : DefaultFollowSmooth;
                    float alpha = 1f - Mathf.Exp(-smooth * dt);
                    next2D = Vector2.Lerp(current2D, target2D, alpha);
                }
            }

            clampedPosition = ClampToBounds(next2D);
            ApplyTransformPosition();
        }

        /// <summary>
        /// Updates <see cref="Camera.rect"/> to maintain an exact centered <c>16:9</c> viewport
        /// (pillarbox left/right when wider, letterbox top/bottom when narrower, full <c>(0, 0, 1, 1)</c>
        /// when already <c>16:9</c>) with zero heap allocations.
        /// </summary>
        /// <param name="screenWidth">Current viewport pixel width.</param>
        /// <param name="screenHeight">Current viewport pixel height.</param>
        /// <returns>The computed normalized viewport <see cref="Rect"/>.</returns>
        public Rect UpdateViewportRect(int screenWidth, int screenHeight)
        {
            if (targetCamera == null)
            {
                TryGetComponent(out targetCamera);
            }

            Rect viewportRect = ComputeViewportRect(screenWidth, screenHeight);
            lastScreenWidth = screenWidth;
            lastScreenHeight = screenHeight;
            lastViewportRect = viewportRect;

            if (targetCamera != null)
            {
                targetCamera.rect = viewportRect;
            }

            return viewportRect;
        }

        /// <summary>
        /// Computes a centered <c>16:9</c> normalized <see cref="Camera.rect"/> for the specified pixel
        /// resolution without heap allocations.
        /// </summary>
        /// <param name="screenWidth">Viewport width in pixels.</param>
        /// <param name="screenHeight">Viewport height in pixels.</param>
        /// <returns>Centered <c>16:9</c> viewport rectangle in normalized <c>[0, 1]</c> coordinates.</returns>
        public static Rect ComputeViewportRect(int screenWidth, int screenHeight)
        {
            if (screenWidth <= 0 || screenHeight <= 0)
            {
                return new Rect(0f, 0f, 1f, 1f);
            }

            float currentAspect = screenWidth / (float)screenHeight;
            if (Mathf.Abs(currentAspect - TargetAspectRatio) <= AspectEpsilon)
            {
                return new Rect(0f, 0f, 1f, 1f);
            }

            if (currentAspect > TargetAspectRatio)
            {
                float scaleWidth = TargetAspectRatio / currentAspect;
                float x = (1f - scaleWidth) * 0.5f;
                return new Rect(x, 0f, scaleWidth, 1f);
            }

            float scaleHeight = currentAspect / TargetAspectRatio;
            float y = (1f - scaleHeight) * 0.5f;
            return new Rect(0f, y, 1f, scaleHeight);
        }

        /// <summary>
        /// Clamps a raw delta time step to <c>[0f, MaxDeltaTime]</c> (<c>0.05s</c>), returning <c>0f</c>
        /// for negative or non-finite values.
        /// </summary>
        /// <param name="rawDeltaTime">Raw delta time in seconds.</param>
        /// <returns>Clamped delta time within <c>[0f, 0.05f]</c>.</returns>
        public static float ClampDeltaTime(float rawDeltaTime)
        {
            if (!IsFinite(rawDeltaTime) || rawDeltaTime <= 0f)
            {
                return 0f;
            }

            return rawDeltaTime > MaxDeltaTime ? MaxDeltaTime : rawDeltaTime;
        }

        private Vector2 ClampToBounds(Vector2 candidate)
        {
            float maxX = MaxClampX;
            float maxY = MaxClampY;
            float clampedX = IsFinite(candidate.x) ? Mathf.Clamp(candidate.x, -maxX, maxX) : 0f;
            float clampedY = IsFinite(candidate.y) ? Mathf.Clamp(candidate.y, -maxY, maxY) : 0f;
            return new Vector2(clampedX, clampedY);
        }

        private void ApplyTransformPosition()
        {
            float safeZ = GetSafeCameraZ();
            transform.position = new Vector3(
                clampedPosition.x + visualPulseOffset.x,
                clampedPosition.y + visualPulseOffset.y,
                safeZ);
        }

        private float GetSafeOrthographicSize()
        {
            return IsFinitePositive(orthographicSize) ? orthographicSize : DefaultOrthographicSize;
        }

        private float GetSafeArenaHalfWidth()
        {
            return IsFinitePositive(arenaHalfWidth) ? arenaHalfWidth : DefaultArenaHalfWidth;
        }

        private float GetSafeArenaHalfHeight()
        {
            return IsFinitePositive(arenaHalfHeight) ? arenaHalfHeight : DefaultArenaHalfHeight;
        }

        private float GetSafeCameraZ()
        {
            return IsFinite(cameraZ) && cameraZ <= -1f ? cameraZ : DefaultCameraZ;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool IsFinitePositive(float value)
        {
            return IsFinite(value) && value > 0f;
        }
    }
}
