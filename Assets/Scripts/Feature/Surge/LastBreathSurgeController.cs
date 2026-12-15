using LastSpark.Core.Health;
using LastSpark.Core.Lifecycle;
using LastSpark.Core.Simulation;
using LastSpark.Core.State;
using LastSpark.Foundation.Events;
using LastSpark.Foundation.Movement;
using UnityEngine;

namespace LastSpark.Feature.Surge
{
    /// <summary>
    /// Feature controller implementing Last-Breath Surge activation, <c>1.5s</c> invulnerability shield,
    /// decoupled <c>5.0s</c> overload buffs (<c>+50%</c> damage, <c>+50%</c> attack speed, <c>+15%</c> move speed),
    /// <c>25.0s</c> base cooldown, <see cref="RunStateManager.IsPlaying"/> freeze gating, and
    /// <c>OnPlayerDied</c> / <c>ResetRun()</c> cleanup (<c>Story 5-1</c>, <c>TR-surge-001</c>, <c>ADR-0006</c>).
    /// </summary>
    /// <remarks>
    /// Implements <see cref="ISurgeTickable"/> (registered with <see cref="SimulationCoordinator.RegisterSurge"/>)
    /// and <see cref="IRunLifecycleResettable"/> (registered with <see cref="RunLifecycleController.RegisterResettable"/>).
    /// Carries zero static mutable state so Unity 6.6 skipped Domain Reload Play Mode sessions remain clean.
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class LastBreathSurgeController : MonoBehaviour, ISurgeTickable, IRunLifecycleResettable
    {
        /// <summary>Maximum per-frame simulation step in seconds (<c>0.05s</c>).</summary>
        public const float MaxDeltaTime = SimulationCoordinator.MaxDeltaTime;

        private const double TimerSnapEpsilon = 0.0001d;
        private const int ThresholdBasisPointsScale = 10000;

        [Header("Configuration")]
        [SerializeField]
        private SurgeConfigSO config;

        [Header("Dependencies")]
        [SerializeField]
        private MonoBehaviour healthServiceBehaviour;

        [SerializeField]
        private PlayerMovement playerMovement;

        [SerializeField]
        private SimulationCoordinator simulationCoordinator;

        [SerializeField]
        private RunLifecycleController runLifecycleController;

        [SerializeField]
        private RunStateManager runStateManager;

        private IHealthDamageService healthService;
        private SurgeConfigSO activeRuntimeConfig;
        private bool ownsRuntimeConfig;
        private bool isSubscribed;

        private SimulationCoordinator registeredCoordinator;
        private RunLifecycleController registeredLifecycleController;

        private SurgeState currentState = SurgeState.Ready;
        private double shieldRemainingTimer;
        private double overloadRemainingTimer;
        private double cooldownRemainingTimer;
        private float surgeDamageBonus;
        private float surgeAttackSpeedBonus;
        private float surgeSpeedBonus;
        private int eliteHealsUsed;
        private int regularHealsUsed;
        private int totalClutchesCount;
        private bool hasMetaCooldownReductionOverride;
        private float metaCooldownReductionOverride;
        private bool skipNextCooldown;

        /// <summary>Current Surge lifecycle state (<see cref="SurgeState.Ready"/>, <see cref="SurgeState.Active"/>, <see cref="SurgeState.Cooldown"/>, or <see cref="SurgeState.Locked"/>).</summary>
        public SurgeState CurrentState => currentState;

        /// <summary><c>true</c> while Surge is in the <see cref="SurgeState.Active"/> overload window.</summary>
        public bool IsSurgeActive => currentState == SurgeState.Active;

        /// <summary><c>true</c> during the initial <c>1.5s</c> invulnerability shield phase of <see cref="SurgeState.Active"/>.</summary>
        public bool IsShieldActive => currentState == SurgeState.Active && shieldRemainingTimer > 0d;

        /// <summary>Current additive damage bonus (<c>0.50f</c> while Active, <c>0.0f</c> otherwise).</summary>
        public float SurgeDamageBonus => surgeDamageBonus;

        /// <summary>Current additive attack speed bonus (<c>0.50f</c> while Active, <c>0.0f</c> otherwise).</summary>
        public float SurgeAttackSpeedBonus => surgeAttackSpeedBonus;

        /// <summary>Current additive movement speed bonus (<c>0.15f</c> while Active, <c>0.0f</c> otherwise).</summary>
        public float SurgeSpeedBonus => surgeSpeedBonus;

        /// <summary>Remaining Surge shield duration in seconds (<c>[0, 1.5]</c>).</summary>
        public float ShieldRemainingTimer => (float)shieldRemainingTimer;

        /// <summary>Remaining Surge overload duration in seconds (<c>[0, 5.0]</c>).</summary>
        public float OverloadRemainingTimer => (float)overloadRemainingTimer;

        /// <summary>Remaining Surge cooldown duration in seconds (<c>[0, 40.0]</c>).</summary>
        public float CooldownRemainingTimer => (float)cooldownRemainingTimer;

        /// <summary>Number of Elite/Boss comeback heals consumed during the current Surge window (<c>0..1</c>).</summary>
        public int EliteHealsUsed => eliteHealsUsed;

        /// <summary>Cumulative HP healed from regular enemy kills during the current Surge window (<c>0..10</c>).</summary>
        public int RegularHealsUsed => regularHealsUsed;

        /// <summary>Total number of Last-Breath Surge clutch activations recorded during the current run (<c>0</c> after <see cref="OnRunReset"/>).</summary>
        public int TotalClutchesCount => totalClutchesCount;

        /// <summary>Active sanitized meta Surge cooldown reduction fraction (<c>[0, 1]</c>, default <c>0.0f</c>).</summary>
        public float MetaCooldownReduction => ResolveMetaCooldownReduction(ResolveConfig());

        /// <summary>Effective post-Surge cooldown duration in seconds (<c>&gt;= 12.0s</c>) with meta reduction applied.</summary>
        public float EffectiveCooldownDuration => ComputeEffectiveCooldownDuration();

        /// <summary>Active immutable <see cref="SurgeConfigSO"/> used by this controller.</summary>
        public SurgeConfigSO Config => ResolveConfig();

        private void Awake()
        {
            ResolveDependencies();
        }

        private void OnEnable()
        {
            ResolveDependencies();
            SubscribeBusEvents();
            SyncCoordinatorRegistration(shouldRegister: true);
            SyncLifecycleRegistration(shouldRegister: true);
        }

        private void OnDisable()
        {
            UnsubscribeBusEvents();
            SyncCoordinatorRegistration(shouldRegister: false);
            SyncLifecycleRegistration(shouldRegister: false);
        }

        private void OnDestroy()
        {
            UnsubscribeBusEvents();
            SyncCoordinatorRegistration(shouldRegister: false);
            SyncLifecycleRegistration(shouldRegister: false);

            if (ownsRuntimeConfig && activeRuntimeConfig != null)
            {
                DestroyRuntimeAsset(activeRuntimeConfig);
                activeRuntimeConfig = null;
                ownsRuntimeConfig = false;
            }
        }

        /// <summary>
        /// Programmatically wires Surge dependencies for runtime bootstrappers or automated tests
        /// without mutating serialized <see cref="ScriptableObject"/> assets.
        /// </summary>
        /// <param name="targetHealthService">Authoritative <see cref="IHealthDamageService"/> receiving <c>ActivateSurgeShield</c>.</param>
        /// <param name="targetPlayerMovement">Optional <see cref="PlayerMovement"/> receiving <c>SetSurgeSpeedBonus</c>.</param>
        /// <param name="targetSimulationCoordinator">Optional <see cref="SimulationCoordinator"/> driving <see cref="ISurgeTickable"/>.</param>
        /// <param name="targetLifecycleController">Optional <see cref="RunLifecycleController"/> driving <see cref="IRunLifecycleResettable"/>.</param>
        /// <param name="targetRunStateManager">Optional <see cref="RunStateManager"/> gating <see cref="TickSurge"/> via <c>IsPlaying</c>.</param>
        /// <param name="targetConfig">Optional immutable <see cref="SurgeConfigSO"/> override.</param>
        public void Configure(
            IHealthDamageService targetHealthService,
            PlayerMovement targetPlayerMovement = null,
            SimulationCoordinator targetSimulationCoordinator = null,
            RunLifecycleController targetLifecycleController = null,
            RunStateManager targetRunStateManager = null,
            SurgeConfigSO targetConfig = null)
        {
            healthService = targetHealthService;
            if (targetHealthService is MonoBehaviour targetBehaviour)
            {
                healthServiceBehaviour = targetBehaviour;
            }

            if (targetPlayerMovement != null)
            {
                playerMovement = targetPlayerMovement;
            }

            if (targetRunStateManager != null)
            {
                runStateManager = targetRunStateManager;
            }

            RebindCoordinatorAndLifecycle(targetSimulationCoordinator, targetLifecycleController);
            ApplyOptionalConfigOverride(targetConfig);
            ResolveDependencies();

            if (isActiveAndEnabled)
            {
                SubscribeBusEvents();
                SyncCoordinatorRegistration(shouldRegister: true);
                SyncLifecycleRegistration(shouldRegister: true);
            }
        }

        /// <summary>
        /// Programmatically wires Surge dependencies along with an explicit runtime
        /// <paramref name="targetMetaCooldownReduction"/> override without mutating serialized assets.
        /// </summary>
        /// <param name="targetHealthService">Authoritative <see cref="IHealthDamageService"/> receiving <c>ActivateSurgeShield</c> and <c>ApplyHeal</c>.</param>
        /// <param name="targetPlayerMovement">Optional <see cref="PlayerMovement"/> receiving <c>SetSurgeSpeedBonus</c>.</param>
        /// <param name="targetSimulationCoordinator">Optional <see cref="SimulationCoordinator"/> driving <see cref="ISurgeTickable"/>.</param>
        /// <param name="targetLifecycleController">Optional <see cref="RunLifecycleController"/> driving <see cref="IRunLifecycleResettable"/>.</param>
        /// <param name="targetRunStateManager">Optional <see cref="RunStateManager"/> gating <see cref="TickSurge"/> via <c>IsPlaying</c>.</param>
        /// <param name="targetConfig">Optional immutable <see cref="SurgeConfigSO"/> override.</param>
        /// <param name="targetMetaCooldownReduction">Meta Surge cooldown reduction fraction (sanitized to <c>[0, 1]</c>).</param>
        public void Configure(
            IHealthDamageService targetHealthService,
            PlayerMovement targetPlayerMovement,
            SimulationCoordinator targetSimulationCoordinator,
            RunLifecycleController targetLifecycleController,
            RunStateManager targetRunStateManager,
            SurgeConfigSO targetConfig,
            float targetMetaCooldownReduction)
        {
            SetMetaSurgeCooldownReduction(targetMetaCooldownReduction);
            Configure(
                targetHealthService,
                targetPlayerMovement,
                targetSimulationCoordinator,
                targetLifecycleController,
                targetRunStateManager,
                targetConfig);
        }

        /// <summary>
        /// Sets the runtime <c>meta_surge_cd_reduction</c> override without mutating serialized
        /// <see cref="SurgeConfigSO"/> assets across Unity 6.6 skipped Domain Reload sessions.
        /// </summary>
        /// <param name="reduction">Fractional cooldown reduction (sanitized to <c>[0, 1]</c>).</param>
        public void SetMetaSurgeCooldownReduction(float reduction)
        {
            hasMetaCooldownReductionOverride = true;
            metaCooldownReductionOverride = SurgeConfigSO.SanitizeCooldownReduction(reduction);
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

        private void ApplyOptionalConfigOverride(SurgeConfigSO targetConfig)
        {
            if (targetConfig == null)
            {
                return;
            }

            if (ownsRuntimeConfig && activeRuntimeConfig != null)
            {
                DestroyRuntimeAsset(activeRuntimeConfig);
                activeRuntimeConfig = null;
                ownsRuntimeConfig = false;
            }

            config = targetConfig;
        }

        /// <summary>
        /// Advances Surge shield, overload, and cooldown timers with zero heap allocations
        /// only while <see cref="RunStateManager.IsPlaying"/> is active and <see cref="Time.timeScale"/> &gt; <c>0</c>.
        /// </summary>
        /// <param name="dt">Frame delta time in seconds (clamped to <c>[0, 0.05]</c>).</param>
        public void TickSurge(float dt)
        {
            if (Time.timeScale <= 0f || (runStateManager != null && !runStateManager.IsPlaying))
            {
                return;
            }

            float clampedDt = ClampDeltaTime(dt);
            if (clampedDt <= 0f)
            {
                return;
            }

            if (currentState == SurgeState.Active)
            {
                if (shieldRemainingTimer > 0d)
                {
                    shieldRemainingTimer = SubtractTimer(shieldRemainingTimer, clampedDt);
                }

                overloadRemainingTimer = SubtractTimer(overloadRemainingTimer, clampedDt);
                if (overloadRemainingTimer <= 0d)
                {
                    TransitionToCooldown();
                }

                return;
            }

            if (currentState == SurgeState.Cooldown)
            {
                cooldownRemainingTimer = SubtractTimer(cooldownRemainingTimer, clampedDt);
                if (cooldownRemainingTimer <= 0d)
                {
                    TransitionToReadyFromCooldown();
                }
            }
        }

        /// <summary>
        /// Clears all active Surge timers and stat modifiers and restores <see cref="SurgeState.Ready"/>
        /// when <see cref="RunLifecycleController.ResetRun"/> executes.
        /// </summary>
        public void OnRunReset()
        {
            ResetSurgeState();
        }

        /// <summary>
        /// Immediately activates or refreshes Last-Breath Surge regardless of player HP or cooldown,
        /// bypassing the post-Surge cooldown so it transitions straight back to <see cref="SurgeState.Ready"/>.
        /// </summary>
        /// <returns><c>true</c> if Surge activated; <c>false</c> if the player is already dead.</returns>
        public bool ActivateSurgeAdminNoCooldown()
        {
            ResolveDependencies();
            bool hasHealth = HasAliveHealthService();
            if (hasHealth && healthService.IsDead)
            {
                return false;
            }

            SurgeConfigSO activeConfig = ResolveConfig();
            SurgeState previousState = currentState;
            currentState = SurgeState.Active;
            skipNextCooldown = true;
            shieldRemainingTimer = activeConfig.ShieldDuration;
            overloadRemainingTimer = activeConfig.OverloadDuration;
            cooldownRemainingTimer = 0d;
            eliteHealsUsed = 0;
            regularHealsUsed = 0;
            totalClutchesCount++;

            surgeDamageBonus = activeConfig.SurgeDamageBonus;
            surgeAttackSpeedBonus = activeConfig.SurgeAttackSpeedBonus;
            surgeSpeedBonus = activeConfig.SurgeMoveSpeedBonus;

            if (playerMovement != null)
            {
                playerMovement.SetSurgeSpeedBonus(surgeSpeedBonus);
            }

            if (hasHealth)
            {
                healthService.ActivateSurgeShield((float)shieldRemainingTimer);
            }

            GameEventBus.RaiseSurgeStateChanged(
                new SurgeStateChangedEvent(previousState, SurgeState.Active, (float)overloadRemainingTimer));
            return true;
        }

        private void HandleLowHpThresholdReached(LowHpThresholdReachedEvent evt)
        {
            TryActivateSurge(evt.CurrentHp, evt.MaxHp);
        }

        private void HandleIncomingHitWhileLowHp(IncomingHitWhileLowHpEvent evt)
        {
            TryActivateSurge(evt.CurrentHp, evt.MaxHp);
        }

        private void HandlePlayerDied()
        {
            shieldRemainingTimer = 0d;
            overloadRemainingTimer = 0d;
            cooldownRemainingTimer = 0d;
            ClearModifiers();

            if (currentState != SurgeState.Locked)
            {
                SurgeState previousState = currentState;
                currentState = SurgeState.Locked;
                GameEventBus.RaiseSurgeStateChanged(
                    new SurgeStateChangedEvent(previousState, SurgeState.Locked, 0f));
            }
        }

        private void HandleRunResetEvent()
        {
            ResetSurgeState();
        }

        private void HandleEnemyKilled(EnemyKilledEvent evt)
        {
            if (currentState != SurgeState.Active)
            {
                return;
            }

            if (!HasAliveHealthService() || healthService.IsDead)
            {
                return;
            }

            SurgeConfigSO activeConfig = ResolveConfig();
            if (IsEliteOrBoss(evt.Type))
            {
                if (eliteHealsUsed >= activeConfig.MaxEliteHealsPerSurge)
                {
                    return;
                }

                int eliteHealAmount = ComputeEliteHealAmount(healthService.MaxHp, activeConfig.EliteHealRatio);
                if (eliteHealAmount <= 0)
                {
                    return;
                }

                int healed = healthService.ApplyHeal(eliteHealAmount, allowAboveLowHpThreshold: true);
                if (healed > 0)
                {
                    eliteHealsUsed++;
                }

                return;
            }

            if (IsRegularEnemy(evt.Type))
            {
                if (regularHealsUsed >= activeConfig.RegularHealCapPerSurge)
                {
                    return;
                }

                int remainingCap = activeConfig.RegularHealCapPerSurge - regularHealsUsed;
                int requestedHeal = Mathf.Min(activeConfig.RegularHealPerKill, remainingCap);
                if (requestedHeal <= 0)
                {
                    return;
                }

                int healed = healthService.ApplyHeal(requestedHeal, allowAboveLowHpThreshold: false);
                if (healed > 0)
                {
                    regularHealsUsed += healed;
                }
            }
        }

        private void TryActivateSurge(int currentHp, int maxHp)
        {
            if (currentState != SurgeState.Ready)
            {
                return;
            }

            bool hasHealth = HasAliveHealthService();
            if (hasHealth && healthService.IsDead)
            {
                return;
            }

            SurgeConfigSO activeConfig = ResolveConfig();
            if (!IsBelowLowHpThreshold(currentHp, maxHp, activeConfig.LowHpThresholdRatio))
            {
                return;
            }

            SurgeState previousState = currentState;
            currentState = SurgeState.Active;
            shieldRemainingTimer = activeConfig.ShieldDuration;
            overloadRemainingTimer = activeConfig.OverloadDuration;
            cooldownRemainingTimer = 0d;
            eliteHealsUsed = 0;
            regularHealsUsed = 0;
            totalClutchesCount++;

            surgeDamageBonus = activeConfig.SurgeDamageBonus;
            surgeAttackSpeedBonus = activeConfig.SurgeAttackSpeedBonus;
            surgeSpeedBonus = activeConfig.SurgeMoveSpeedBonus;

            if (playerMovement != null)
            {
                playerMovement.SetSurgeSpeedBonus(surgeSpeedBonus);
            }

            if (hasHealth)
            {
                healthService.ActivateSurgeShield((float)shieldRemainingTimer);
            }

            GameEventBus.RaiseSurgeStateChanged(
                new SurgeStateChangedEvent(previousState, SurgeState.Active, (float)overloadRemainingTimer));
        }

        private void TransitionToCooldown()
        {
            shieldRemainingTimer = 0d;
            overloadRemainingTimer = 0d;
            ClearModifiers();

            if (skipNextCooldown)
            {
                skipNextCooldown = false;
                cooldownRemainingTimer = 0d;
                currentState = SurgeState.Ready;
                GameEventBus.RaiseSurgeStateChanged(
                    new SurgeStateChangedEvent(SurgeState.Active, SurgeState.Ready, 0f));
                return;
            }

            float effectiveCooldown = ComputeEffectiveCooldownDuration();
            cooldownRemainingTimer = effectiveCooldown;
            currentState = SurgeState.Cooldown;

            GameEventBus.RaiseSurgeStateChanged(
                new SurgeStateChangedEvent(SurgeState.Active, SurgeState.Cooldown, effectiveCooldown));
        }

        private void TransitionToReadyFromCooldown()
        {
            cooldownRemainingTimer = 0d;
            currentState = SurgeState.Ready;

            GameEventBus.RaiseSurgeStateChanged(
                new SurgeStateChangedEvent(SurgeState.Cooldown, SurgeState.Ready, 0f));
        }

        private void ResetSurgeState()
        {
            shieldRemainingTimer = 0d;
            overloadRemainingTimer = 0d;
            cooldownRemainingTimer = 0d;
            skipNextCooldown = false;
            eliteHealsUsed = 0;
            regularHealsUsed = 0;
            totalClutchesCount = 0;
            ClearModifiers();

            if (currentState != SurgeState.Ready)
            {
                SurgeState previousState = currentState;
                currentState = SurgeState.Ready;
                GameEventBus.RaiseSurgeStateChanged(
                    new SurgeStateChangedEvent(previousState, SurgeState.Ready, 0f));
            }
        }

        private void ClearModifiers()
        {
            surgeDamageBonus = 0f;
            surgeAttackSpeedBonus = 0f;
            surgeSpeedBonus = 0f;

            if (playerMovement != null)
            {
                playerMovement.SetSurgeSpeedBonus(0f);
            }
        }

        private void ResolveDependencies()
        {
            if (!HasAliveHealthService())
            {
                healthService = null;
                if (healthServiceBehaviour != null && healthServiceBehaviour is IHealthDamageService resolvedFromField)
                {
                    healthService = resolvedFromField;
                }
                else
                {
                    TryGetComponent(out healthService);
                }
            }

            if (playerMovement == null)
            {
                TryGetComponent(out playerMovement);
            }
        }

        private bool HasAliveHealthService()
        {
            return healthService != null && (!(healthService is Object unityObj) || unityObj != null);
        }

        private SurgeConfigSO ResolveConfig()
        {
            if (config != null)
            {
                return config;
            }

            if (activeRuntimeConfig == null)
            {
                activeRuntimeConfig = SurgeConfigSO.CreateRuntimeFallback();
                ownsRuntimeConfig = true;
            }

            return activeRuntimeConfig;
        }

        private void SubscribeBusEvents()
        {
            if (isSubscribed)
            {
                return;
            }

            GameEventBus.OnLowHpThresholdReached -= HandleLowHpThresholdReached;
            GameEventBus.OnLowHpThresholdReached += HandleLowHpThresholdReached;

            GameEventBus.OnIncomingHitWhileLowHp -= HandleIncomingHitWhileLowHp;
            GameEventBus.OnIncomingHitWhileLowHp += HandleIncomingHitWhileLowHp;

            GameEventBus.OnEnemyKilled -= HandleEnemyKilled;
            GameEventBus.OnEnemyKilled += HandleEnemyKilled;

            GameEventBus.OnPlayerDied -= HandlePlayerDied;
            GameEventBus.OnPlayerDied += HandlePlayerDied;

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

            GameEventBus.OnLowHpThresholdReached -= HandleLowHpThresholdReached;
            GameEventBus.OnIncomingHitWhileLowHp -= HandleIncomingHitWhileLowHp;
            GameEventBus.OnEnemyKilled -= HandleEnemyKilled;
            GameEventBus.OnPlayerDied -= HandlePlayerDied;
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

        private float ResolveMetaCooldownReduction(SurgeConfigSO activeConfig)
        {
            return hasMetaCooldownReductionOverride
                ? metaCooldownReductionOverride
                : activeConfig.MetaCooldownReduction;
        }

        private float ComputeEffectiveCooldownDuration()
        {
            SurgeConfigSO activeConfig = ResolveConfig();
            return activeConfig.ComputeEffectiveCooldown(ResolveMetaCooldownReduction(activeConfig));
        }

        private static int ComputeEliteHealAmount(int maxHp, float eliteHealRatio)
        {
            if (maxHp <= 0)
            {
                return 0;
            }

            return Mathf.Max(0, Mathf.RoundToInt(maxHp * eliteHealRatio));
        }

        private static bool IsEliteOrBoss(EnemyType enemyType)
        {
            return enemyType == EnemyType.ElitePumpkinLord || enemyType == EnemyType.LordOfShadows;
        }

        private static bool IsRegularEnemy(EnemyType enemyType)
        {
            return enemyType == EnemyType.Bat
                || enemyType == EnemyType.Skeleton
                || enemyType == EnemyType.PumpkinGhoul;
        }

        private static bool IsBelowLowHpThreshold(int currentHp, int maxHp, float thresholdRatio)
        {
            if (currentHp <= 0 || maxHp <= 0)
            {
                return false;
            }

            long thresholdBasisPoints = Mathf.RoundToInt(thresholdRatio * ThresholdBasisPointsScale);
            return (currentHp * (long)ThresholdBasisPointsScale) < (maxHp * thresholdBasisPoints);
        }

        private static float ClampDeltaTime(float rawDeltaTime)
        {
            if (float.IsNaN(rawDeltaTime) || float.IsInfinity(rawDeltaTime) || rawDeltaTime <= 0f)
            {
                return 0f;
            }

            return rawDeltaTime > MaxDeltaTime ? MaxDeltaTime : rawDeltaTime;
        }

        private static double SubtractTimer(double remaining, float delta)
        {
            double next = remaining - delta;
            return next <= TimerSnapEpsilon ? 0d : next;
        }

        private static void DestroyRuntimeAsset(ScriptableObject asset)
        {
            if (Application.isPlaying)
            {
                Destroy(asset);
            }
            else
            {
                DestroyImmediate(asset);
            }
        }
    }
}
