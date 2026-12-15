using LastSpark.Core.Lifecycle;
using LastSpark.Core.Simulation;
using LastSpark.Core.State;
using LastSpark.Foundation.Events;
using LastSpark.Foundation.Movement;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace LastSpark.Feature.Surge
{
    /// <summary>
    /// Drives the visual and game-feel feedback layer for Last-Breath Surge (<c>Story 5-3</c>, <c>TR-surge-003</c>,
    /// <c>ADR-0004</c>): mutates the single existing player <see cref="Light2D"/> in place
    /// (<c>#FFB347</c> -&gt; <c>#E63946</c>, zero spawned <see cref="Light2D"/> components), displays and rotates
    /// the colorblind-safe pixel-art sawtooth ring (<c>1.5s</c> with rapid blink in <c>[1.1s..1.5s]</c>),
    /// triggers the <c>0.04s</c> post-clamp micro screen pulse (<c>&lt;= 0.1f</c>) via
    /// <see cref="PixelCameraFollow.SetVisualPulseOffset"/>, and restores baseline state on expiry or <c>ResetRun()</c>.
    /// </summary>
    /// <remarks>
    /// Stores zero static mutable state for Unity 6.6 skipped Domain Reload compatibility and allocates
    /// zero heap bytes on tick/event paths.
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class SurgeVisualFeedback : MonoBehaviour, ISurgeTickable, IRunLifecycleResettable
    {
        /// <summary>Default baseline Lantern Ember color (<c>#FFB347</c>).</summary>
        public static readonly Color DefaultEmberLightColor = new Color(1f, 179f / 255f, 71f / 255f, 1f);

        /// <summary>Default Surge Inferno Crimson color (<c>#E63946</c>).</summary>
        public static readonly Color DefaultInfernoLightColor = new Color(230f / 255f, 57f / 255f, 70f / 255f, 1f);

        /// <summary>Default Surge white-hot core highlight color (<c>#FFF3B0</c>).</summary>
        public static readonly Color DefaultCoreHighlightColor = new Color(1f, 243f / 255f, 176f / 255f, 1f);

        /// <summary>Default baseline player <see cref="Light2D"/> intensity (<c>1.6f</c>).</summary>
        public const float DefaultBaselineLightIntensity = 1.6f;

        /// <summary>Default Surge active player <see cref="Light2D"/> intensity (<c>2.2f</c>).</summary>
        public const float DefaultSurgeLightIntensity = 2.2f;

        /// <summary>Default final shield blink window duration in seconds (<c>0.4s</c>, covering <c>[1.1s..1.5s]</c>).</summary>
        public const float DefaultBlinkWindowDuration = 0.4f;

        /// <summary>Default rapid blink half-period in seconds (<c>0.05s</c> = <c>10 Hz</c>).</summary>
        public const float DefaultBlinkHalfPeriod = 0.05f;

        /// <summary>Default sawtooth ring rotation speed in degrees per second (<c>240 deg/s</c>).</summary>
        public const float DefaultRingRotationSpeed = 240f;

        /// <summary>Default Surge activation micro screen pulse duration in seconds (<c>0.04s</c>).</summary>
        public const float DefaultPulseDuration = 0.04f;

        /// <summary>Default Surge activation micro screen pulse amplitude in world units (<c>0.08u &lt;= 0.1u</c>).</summary>
        public const float DefaultPulseAmplitude = 0.08f;

        private const double TimerSnapEpsilon = 0.0001d;
        private const double BlinkPhaseEpsilon = 0.00001d;

        [Header("Targets")]
        [SerializeField]
        private Light2D playerPointLight;

        [SerializeField]
        private SpriteRenderer sawtoothRingRenderer;

        [SerializeField]
        private PixelCameraFollow cameraFollow;

        [SerializeField]
        private LastBreathSurgeController surgeController;

        [SerializeField]
        private SimulationCoordinator simulationCoordinator;

        [SerializeField]
        private RunLifecycleController runLifecycleController;

        [SerializeField]
        private RunStateManager runStateManager;

        [Header("Ember-to-Inferno Light2D Tuning")]
        [SerializeField]
        private Color emberLightColor = DefaultEmberLightColor;

        [SerializeField]
        private Color infernoLightColor = DefaultInfernoLightColor;

        [SerializeField]
        private float baselineLightIntensity = DefaultBaselineLightIntensity;

        [SerializeField]
        private float surgeLightIntensity = DefaultSurgeLightIntensity;

        [Header("Sawtooth Shield Ring Tuning")]
        [SerializeField]
        private float shieldDuration = SurgeConfigSO.DefaultShieldDuration;

        [SerializeField]
        private float blinkWindowDuration = DefaultBlinkWindowDuration;

        [SerializeField]
        private float blinkHalfPeriod = DefaultBlinkHalfPeriod;

        [SerializeField]
        private float ringRotationSpeedDegPerSec = DefaultRingRotationSpeed;

        [Header("Micro Screen Pulse Tuning (ADR-0004)")]
        [SerializeField]
        private float pulseDuration = DefaultPulseDuration;

        [SerializeField]
        private float pulseAmplitude = DefaultPulseAmplitude;

        private bool isSubscribed;
        private SimulationCoordinator registeredCoordinator;
        private RunLifecycleController registeredLifecycleController;

        private bool isSurgeVisualActive;
        private bool isShieldRingActive;
        private bool isShowcasePreviewActive;
        private double shieldRemainingTimer;
        private double pulseRemainingTimer;
        private float ringRotationDegrees;
        private Vector2 currentPulseOffset;
        private int pulseSequenceIndex;

        /// <summary>Single existing player <see cref="Light2D"/> mutated in place during Surge.</summary>
        public Light2D PlayerPointLight => playerPointLight;

        /// <summary>Colorblind-safe pixel-art sawtooth shield ring <see cref="SpriteRenderer"/>.</summary>
        public SpriteRenderer SawtoothRingRenderer => sawtoothRingRenderer;

        /// <summary>Camera controller receiving post-clamp <c>0.04s</c> micro screen pulse offsets.</summary>
        public PixelCameraFollow CameraFollow => cameraFollow;

        /// <summary>Optional <see cref="LastBreathSurgeController"/> supplying shield duration config.</summary>
        public LastBreathSurgeController SurgeController => surgeController;

        /// <summary>Baseline Lantern Ember color (<c>#FFB347</c>).</summary>
        public Color EmberLightColor => emberLightColor;

        /// <summary>Surge Inferno Crimson color (<c>#E63946</c>).</summary>
        public Color InfernoLightColor => infernoLightColor;

        /// <summary><c>true</c> while Surge visual state (<c>#E63946</c> lantern shift) is active.</summary>
        public bool IsSurgeVisualActive => isSurgeVisualActive;

        /// <summary><c>true</c> while the <c>1.5s</c> sawtooth shield ring window is active.</summary>
        public bool IsShieldRingActive => isShieldRingActive;

        /// <summary><c>true</c> when steady showcase preview mode is active.</summary>
        public bool IsShowcasePreviewActive => isShowcasePreviewActive;

        /// <summary><c>true</c> while the sawtooth ring is currently visible (taking <c>[1.1s..1.5s]</c> blink into account).</summary>
        public bool IsRingVisible => sawtoothRingRenderer != null
            && sawtoothRingRenderer.enabled
            && sawtoothRingRenderer.gameObject.activeInHierarchy;

        /// <summary><c>true</c> during the final <c>0.4s</c> (<c>[1.1s..1.5s]</c>) rapid blink window of the shield ring.</summary>
        public bool IsShieldBlinkPhase => isShieldRingActive
            && shieldRemainingTimer > 0d
            && shieldRemainingTimer <= GetSafeBlinkWindow();

        /// <summary><c>true</c> while the <c>0.04s</c> micro screen pulse is active.</summary>
        public bool IsPulseActive => pulseRemainingTimer > 0d;

        /// <summary>Remaining shield ring display timer in seconds.</summary>
        public float ShieldVisualRemainingTimer => (float)shieldRemainingTimer;

        /// <summary>Remaining micro screen pulse timer in seconds.</summary>
        public float PulseRemainingTimer => (float)pulseRemainingTimer;

        /// <summary>Current Z rotation angle of the sawtooth ring in degrees (<c>[0, 360)</c>).</summary>
        public float RingRotationDegrees => ringRotationDegrees;

        /// <summary>Current micro screen pulse offset applied to <see cref="PixelCameraFollow"/> (<c>magnitude &lt;= 0.1f</c>).</summary>
        public Vector2 CurrentPulseOffset => currentPulseOffset;

        private void Awake()
        {
            ApplyBaselineVisuals();
        }

        private void OnEnable()
        {
            SubscribeBusEvents();
            SyncCoordinatorRegistration(shouldRegister: true);
            SyncLifecycleRegistration(shouldRegister: true);

            if (surgeController != null && surgeController.IsSurgeActive)
            {
                ActivateSurgeVisuals(triggerPulse: false);
            }
            else
            {
                DeactivateSurgeVisuals();
            }
        }

        private void OnDisable()
        {
            UnsubscribeBusEvents();
            SyncCoordinatorRegistration(shouldRegister: false);
            SyncLifecycleRegistration(shouldRegister: false);
            ClearPulseOffset();
        }

        private void OnDestroy()
        {
            UnsubscribeBusEvents();
            SyncCoordinatorRegistration(shouldRegister: false);
            SyncLifecycleRegistration(shouldRegister: false);
            ClearPulseOffset();
        }

        private void Update()
        {
            // When SimulationCoordinator is wired, TickSurge advances visual timers deterministically once per step.
            if (simulationCoordinator != null)
            {
                return;
            }

            TickVisualFeedback(Time.deltaTime);
        }

        /// <summary>
        /// Programmatically wires visual feedback targets for runtime bootstrappers, scene builders,
        /// and automated EditMode/PlayMode tests without spawning any <see cref="Light2D"/> components.
        /// </summary>
        /// <param name="targetPointLight">Single existing player <see cref="Light2D"/> to mutate in place.</param>
        /// <param name="targetSawtoothRingRenderer">Child <see cref="SpriteRenderer"/> displaying <c>SurgeSawtoothRing.png</c>.</param>
        /// <param name="targetCameraFollow">Camera follow controller receiving <c>0.04s</c> post-clamp pulse offsets.</param>
        /// <param name="targetSurgeController">Optional <see cref="LastBreathSurgeController"/> providing config durations.</param>
        /// <param name="targetSimulationCoordinator">Optional <see cref="SimulationCoordinator"/> driving <see cref="ISurgeTickable"/>.</param>
        /// <param name="targetLifecycleController">Optional <see cref="RunLifecycleController"/> driving <see cref="IRunLifecycleResettable"/>.</param>
        /// <param name="targetRunStateManager">Optional <see cref="RunStateManager"/> gating ticks via <c>IsPlaying</c>.</param>
        public void Configure(
            Light2D targetPointLight,
            SpriteRenderer targetSawtoothRingRenderer,
            PixelCameraFollow targetCameraFollow = null,
            LastBreathSurgeController targetSurgeController = null,
            SimulationCoordinator targetSimulationCoordinator = null,
            RunLifecycleController targetLifecycleController = null,
            RunStateManager targetRunStateManager = null)
        {
            playerPointLight = targetPointLight;
            sawtoothRingRenderer = targetSawtoothRingRenderer;
            if (targetCameraFollow != null)
            {
                cameraFollow = targetCameraFollow;
            }

            if (targetSurgeController != null)
            {
                surgeController = targetSurgeController;
            }

            if (targetRunStateManager != null)
            {
                runStateManager = targetRunStateManager;
            }

            RebindCoordinatorAndLifecycle(targetSimulationCoordinator, targetLifecycleController);
            ApplyBaselineVisuals();

            if (isActiveAndEnabled)
            {
                SubscribeBusEvents();
                SyncCoordinatorRegistration(shouldRegister: true);
                SyncLifecycleRegistration(shouldRegister: true);

                if (surgeController != null && surgeController.IsSurgeActive)
                {
                    ActivateSurgeVisuals(triggerPulse: false);
                }
                else
                {
                    DeactivateSurgeVisuals();
                }
            }
        }

        /// <summary>
        /// Enables or disables steady showcase preview mode (used in <c>SampleScene.unity</c> for WebGL
        /// frame capture of the <c>#E63946</c> lantern shift and rotating <c>#FFF3B0</c>/<c>#E63946</c> sawtooth ring).
        /// </summary>
        /// <param name="active"><c>true</c> to hold showcase Surge visuals active; <c>false</c> to restore normal baseline.</param>
        public void SetShowcasePreview(bool active)
        {
            isShowcasePreviewActive = active;
            if (active)
            {
                ApplyShowcaseVisuals();
            }
            else if (!isSurgeVisualActive)
            {
                ApplyBaselineVisuals();
            }
        }

        /// <summary>
        /// Advances Surge visual timers (ring rotation, <c>[1.1s..1.5s]</c> rapid blink, ring expiry,
        /// and <c>0.04s</c> camera pulse decay) via <see cref="ISurgeTickable"/> with zero heap allocations.
        /// </summary>
        /// <param name="dt">Frame delta time in seconds (clamped to <c>[0, 0.05]</c>).</param>
        public void TickSurge(float dt)
        {
            TickVisualFeedback(dt);
        }

        /// <summary>
        /// Advances Surge visual timers (ring rotation, <c>[1.1s..1.5s]</c> rapid blink, ring expiry,
        /// and <c>0.04s</c> camera pulse decay) gated on <see cref="RunStateManager.IsPlaying"/> and
        /// <see cref="Time.timeScale"/> &gt; <c>0</c>, with zero heap allocations.
        /// </summary>
        /// <param name="rawDeltaTime">Frame delta time in seconds (clamped to <c>[0, 0.05]</c>).</param>
        public void TickVisualFeedback(float rawDeltaTime)
        {
            if (Time.timeScale <= 0f || (runStateManager != null && !runStateManager.IsPlaying))
            {
                return;
            }

            float dt = ClampDeltaTime(rawDeltaTime);
            if (dt <= 0f)
            {
                return;
            }

            if (pulseRemainingTimer > 0d)
            {
                pulseRemainingTimer = SubtractTimer(pulseRemainingTimer, dt);
                if (pulseRemainingTimer <= 0d)
                {
                    ClearPulseOffset();
                }
            }

            if (isShieldRingActive)
            {
                shieldRemainingTimer = SubtractTimer(shieldRemainingTimer, dt);
                if (shieldRemainingTimer <= 0d)
                {
                    shieldRemainingTimer = 0d;
                    isShieldRingActive = false;
                    SetRingVisible(false);
                }
                else
                {
                    AdvanceRingRotation(dt);
                    UpdateShieldRingBlinkVisibility();
                }

                return;
            }

            if (isShowcasePreviewActive && !isSurgeVisualActive)
            {
                ApplyShowcaseVisuals();
                AdvanceRingRotation(dt);
            }
        }

        /// <summary>
        /// Clears active Surge visual overrides, restores <c>#FFB347</c> on <see cref="PlayerPointLight"/>,
        /// hides the sawtooth ring, and zeroes any camera pulse offset on run reset.
        /// </summary>
        public void OnRunReset()
        {
            isShowcasePreviewActive = false;
            DeactivateSurgeVisuals();
        }

        private void HandleSurgeStateChanged(SurgeStateChangedEvent evt)
        {
            if (evt.CurrentState == SurgeState.Active)
            {
                if (!isSurgeVisualActive || evt.PreviousState != SurgeState.Active)
                {
                    ActivateSurgeVisuals(triggerPulse: true);
                }

                return;
            }

            DeactivateSurgeVisuals();
        }

        private void HandleRunResetEvent()
        {
            OnRunReset();
        }

        private void ActivateSurgeVisuals(bool triggerPulse)
        {
            isSurgeVisualActive = true;
            ApplyInfernoLight();

            float resolvedShieldDuration = ResolveShieldDuration();
            shieldRemainingTimer = resolvedShieldDuration;
            isShieldRingActive = resolvedShieldDuration > 0f;
            ringRotationDegrees = 0f;
            ApplyRingRotation();
            SetRingVisible(isShieldRingActive);

            if (triggerPulse)
            {
                TriggerMicroScreenPulse();
            }
        }

        private void DeactivateSurgeVisuals()
        {
            isSurgeVisualActive = false;
            isShieldRingActive = false;
            shieldRemainingTimer = 0d;
            ringRotationDegrees = 0f;
            ClearPulseOffset();

            if (isShowcasePreviewActive)
            {
                ApplyShowcaseVisuals();
            }
            else
            {
                ApplyBaselineVisuals();
            }
        }

        private void ApplyBaselineVisuals()
        {
            if (playerPointLight != null)
            {
                playerPointLight.color = emberLightColor;
                playerPointLight.intensity = GetSafeBaselineIntensity();
            }

            ApplyRingRotation();
            SetRingVisible(false);
        }

        private void ApplyShowcaseVisuals()
        {
            ApplyInfernoLight();
            SetRingVisible(true);
        }

        private void ApplyInfernoLight()
        {
            if (playerPointLight != null)
            {
                playerPointLight.color = infernoLightColor;
                playerPointLight.intensity = GetSafeSurgeIntensity();
            }
        }

        private void TriggerMicroScreenPulse()
        {
            float safeDuration = GetSafePulseDuration();
            float safeAmplitude = GetSafePulseAmplitude();
            if (safeDuration <= 0f || safeAmplitude <= 0f)
            {
                ClearPulseOffset();
                return;
            }

            pulseRemainingTimer = safeDuration;
            currentPulseOffset = ComputePulseVector(pulseSequenceIndex, safeAmplitude);
            pulseSequenceIndex++;

            if (cameraFollow != null)
            {
                cameraFollow.SetVisualPulseOffset(currentPulseOffset);
            }
        }

        private void ClearPulseOffset()
        {
            pulseRemainingTimer = 0d;
            currentPulseOffset = Vector2.zero;

            if (cameraFollow != null)
            {
                cameraFollow.SetVisualPulseOffset(Vector2.zero);
            }
        }

        private void AdvanceRingRotation(float dt)
        {
            ringRotationDegrees = Mathf.Repeat(ringRotationDegrees + (GetSafeRotationSpeed() * dt), 360f);
            ApplyRingRotation();
        }

        private void ApplyRingRotation()
        {
            if (sawtoothRingRenderer != null)
            {
                sawtoothRingRenderer.transform.localRotation = Quaternion.Euler(0f, 0f, ringRotationDegrees);
            }
        }

        private void UpdateShieldRingBlinkVisibility()
        {
            double blinkWindow = GetSafeBlinkWindow();
            if (shieldRemainingTimer > blinkWindow)
            {
                SetRingVisible(true);
                return;
            }

            double blinkElapsed = blinkWindow - shieldRemainingTimer;
            double halfPeriod = GetSafeBlinkHalfPeriod();
            int phase = (int)((blinkElapsed + BlinkPhaseEpsilon) / halfPeriod);
            SetRingVisible((phase & 1) == 0);
        }

        private void SetRingVisible(bool visible)
        {
            if (sawtoothRingRenderer != null)
            {
                sawtoothRingRenderer.enabled = visible;
            }
        }

        private void RebindCoordinatorAndLifecycle(
            SimulationCoordinator targetSimulationCoordinator,
            RunLifecycleController targetLifecycleController)
        {
            if (targetSimulationCoordinator != null && !ReferenceEquals(simulationCoordinator, targetSimulationCoordinator))
            {
                SyncCoordinatorRegistration(shouldRegister: false);
                simulationCoordinator = targetSimulationCoordinator;
            }

            if (targetLifecycleController != null && !ReferenceEquals(runLifecycleController, targetLifecycleController))
            {
                SyncLifecycleRegistration(shouldRegister: false);
                runLifecycleController = targetLifecycleController;
            }
        }

        private void SubscribeBusEvents()
        {
            if (isSubscribed)
            {
                return;
            }

            GameEventBus.OnSurgeStateChanged -= HandleSurgeStateChanged;
            GameEventBus.OnSurgeStateChanged += HandleSurgeStateChanged;

            GameEventBus.OnRunReset -= HandleRunResetEvent;
            GameEventBus.OnRunReset += HandleRunResetEvent;

            isSubscribed = true;
        }

        private void UnsubscribeBusEvents()
        {
            if (!isSubscribed)
            {
                return;
            }

            GameEventBus.OnSurgeStateChanged -= HandleSurgeStateChanged;
            GameEventBus.OnRunReset -= HandleRunResetEvent;

            isSubscribed = false;
        }

        private void SyncCoordinatorRegistration(bool shouldRegister)
        {
            if (registeredCoordinator != null && (!shouldRegister || !ReferenceEquals(registeredCoordinator, simulationCoordinator)))
            {
                registeredCoordinator.UnregisterSurge(this);
                registeredCoordinator = null;
            }

            if (shouldRegister && simulationCoordinator != null && registeredCoordinator == null)
            {
                simulationCoordinator.RegisterSurge(this);
                registeredCoordinator = simulationCoordinator;
            }
        }

        private void SyncLifecycleRegistration(bool shouldRegister)
        {
            if (registeredLifecycleController != null && (!shouldRegister || !ReferenceEquals(registeredLifecycleController, runLifecycleController)))
            {
                registeredLifecycleController.UnregisterResettable(this);
                registeredLifecycleController = null;
            }

            if (shouldRegister && runLifecycleController != null && registeredLifecycleController == null)
            {
                runLifecycleController.RegisterResettable(this);
                registeredLifecycleController = runLifecycleController;
            }
        }

        private float ResolveShieldDuration()
        {
            if (surgeController != null && surgeController.Config != null)
            {
                return Mathf.Max(0f, surgeController.Config.ShieldDuration);
            }

            return IsFinitePositive(shieldDuration) ? shieldDuration : SurgeConfigSO.DefaultShieldDuration;
        }

        private float GetSafeBaselineIntensity()
        {
            return IsFinitePositive(baselineLightIntensity) ? baselineLightIntensity : DefaultBaselineLightIntensity;
        }

        private float GetSafeSurgeIntensity()
        {
            return IsFinitePositive(surgeLightIntensity) ? surgeLightIntensity : DefaultSurgeLightIntensity;
        }

        private double GetSafeBlinkWindow()
        {
            return IsFinite(blinkWindowDuration) && blinkWindowDuration >= 0f
                ? blinkWindowDuration
                : DefaultBlinkWindowDuration;
        }

        private double GetSafeBlinkHalfPeriod()
        {
            return IsFinitePositive(blinkHalfPeriod) ? blinkHalfPeriod : DefaultBlinkHalfPeriod;
        }

        private float GetSafeRotationSpeed()
        {
            return IsFinite(ringRotationSpeedDegPerSec) ? ringRotationSpeedDegPerSec : DefaultRingRotationSpeed;
        }

        private float GetSafePulseDuration()
        {
            return IsFinite(pulseDuration) && pulseDuration >= 0f ? pulseDuration : DefaultPulseDuration;
        }

        private float GetSafePulseAmplitude()
        {
            float raw = IsFinite(pulseAmplitude) && pulseAmplitude >= 0f ? pulseAmplitude : DefaultPulseAmplitude;
            return Mathf.Min(raw, PixelCameraFollow.MaxVisualPulseRadius);
        }

        private static Vector2 ComputePulseVector(int sequenceIndex, float amplitude)
        {
            switch (sequenceIndex & 3)
            {
                case 0:
                    return new Vector2(0.8f * amplitude, 0.6f * amplitude);
                case 1:
                    return new Vector2(-0.8f * amplitude, 0.6f * amplitude);
                case 2:
                    return new Vector2(0.8f * amplitude, -0.6f * amplitude);
                default:
                    return new Vector2(-0.8f * amplitude, -0.6f * amplitude);
            }
        }

        private static float ClampDeltaTime(float rawDeltaTime)
        {
            if (!IsFinite(rawDeltaTime) || rawDeltaTime <= 0f)
            {
                return 0f;
            }

            return rawDeltaTime > SimulationCoordinator.MaxDeltaTime ? SimulationCoordinator.MaxDeltaTime : rawDeltaTime;
        }

        private static double SubtractTimer(double remaining, float delta)
        {
            double next = remaining - delta;
            return next <= TimerSnapEpsilon ? 0d : next;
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
