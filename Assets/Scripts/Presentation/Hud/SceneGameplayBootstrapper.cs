using LastSpark.Core.Health;
using LastSpark.Core.Lifecycle;
using LastSpark.Core.Progression;
using LastSpark.Core.Simulation;
using LastSpark.Core.State;
using LastSpark.Feature.Combat;
using LastSpark.Feature.Surge;
using LastSpark.Feature.WaveAi;
using LastSpark.Foundation.Config;
using UnityEngine;

namespace LastSpark.Presentation.Hud
{
    /// <summary>
    /// Lightweight scene bootstrapper connecting Core simulation services (<see cref="HealthDamageService"/>,
    /// <see cref="XpDraftService"/>) with <see cref="SimulationCoordinator"/> and
    /// <see cref="RunLifecycleController"/> on scene startup (<c>Story 8-3</c>, <c>ADR-0003</c>, <c>ADR-0006</c>).
    /// Zero mutable static state for Unity 6.6 skipped Domain Reload hygiene.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-40)]
    public sealed class SceneGameplayBootstrapper : MonoBehaviour
    {
        [Header("Orchestration")]
        [SerializeField]
        private SimulationCoordinator simulationCoordinator;

        [SerializeField]
        private RunLifecycleController runLifecycleController;

        [SerializeField]
        private RunStateManager runStateManager;

        [SerializeField]
        private RunFeatureFlags featureFlags;

        [Header("Core Services")]
        [SerializeField]
        private HealthDamageService healthDamageService;

        [SerializeField]
        private XpDraftService xpDraftService;

        [Header("Feature Services")]
        [SerializeField]
        private AutoWeaponManager autoWeaponManager;

        [SerializeField]
        private LastBreathSurgeController surgeController;

        [SerializeField]
        private WaveDirector waveDirector;

        [SerializeField]
        private EnemySteering2D enemySteering;

        [SerializeField]
        private BossTelegraphVisual bossTelegraphVisual;

        [Header("Visual Atmosphere")]
        [SerializeField]
        private ArenaMoodController arenaMoodController;

        private bool isRegistered;

        private void OnEnable()
        {
            RegisterCoreSceneSystems();
        }

        private void OnDisable()
        {
            UnregisterCoreSceneSystems();
        }

        private void OnDestroy()
        {
            UnregisterCoreSceneSystems();
        }

        /// <summary>
        /// Resolves missing references and registers Core/Feature participants cleanly into
        /// <see cref="SimulationCoordinator"/> and <see cref="RunLifecycleController"/>.
        /// </summary>
        public void RegisterCoreSceneSystems()
        {
            if (isRegistered)
            {
                return;
            }

            if (simulationCoordinator == null) simulationCoordinator = FindAnyObjectByType<SimulationCoordinator>();
            if (runLifecycleController == null) runLifecycleController = FindAnyObjectByType<RunLifecycleController>();
            if (runStateManager == null) runStateManager = FindAnyObjectByType<RunStateManager>();
            if (healthDamageService == null) healthDamageService = FindAnyObjectByType<HealthDamageService>();
            if (xpDraftService == null) xpDraftService = FindAnyObjectByType<XpDraftService>();
            if (autoWeaponManager == null) autoWeaponManager = FindAnyObjectByType<AutoWeaponManager>();
            if (surgeController == null) surgeController = FindAnyObjectByType<LastBreathSurgeController>();
            if (waveDirector == null) waveDirector = FindAnyObjectByType<WaveDirector>();
            if (enemySteering == null) enemySteering = FindAnyObjectByType<EnemySteering2D>();
            if (bossTelegraphVisual == null) bossTelegraphVisual = FindAnyObjectByType<BossTelegraphVisual>();
            if (arenaMoodController == null) arenaMoodController = FindAnyObjectByType<ArenaMoodController>();

            if (xpDraftService != null)
            {
                xpDraftService.ConfigureDraftDependencies(
                    healthDamageService,
                    autoWeaponManager,
                    featureFlags,
                    runStateManager);
            }

            if (simulationCoordinator != null)
            {
                simulationCoordinator.RegisterSystem(enemySteering);
                simulationCoordinator.RegisterSystem(healthDamageService);
                simulationCoordinator.RegisterSystem(autoWeaponManager);
                simulationCoordinator.RegisterSystem(waveDirector);
                simulationCoordinator.RegisterSystem(xpDraftService);
                simulationCoordinator.RegisterSystem(surgeController);
            }

            if (runLifecycleController != null)
            {
                runLifecycleController.RegisterResettable(runStateManager);
                runLifecycleController.RegisterResettable(healthDamageService);
                runLifecycleController.RegisterResettable(xpDraftService);
                runLifecycleController.RegisterResettable(autoWeaponManager);
                runLifecycleController.RegisterResettable(surgeController);
                runLifecycleController.RegisterResettable(waveDirector);
                runLifecycleController.RegisterResettable(enemySteering);
                runLifecycleController.RegisterResettable(bossTelegraphVisual);
                runLifecycleController.RegisterResettable(arenaMoodController);
            }

            isRegistered = true;
        }

        private void UnregisterCoreSceneSystems()
        {
            if (!isRegistered)
            {
                return;
            }

            if (simulationCoordinator != null)
            {
                simulationCoordinator.UnregisterSystem(enemySteering);
                simulationCoordinator.UnregisterSystem(healthDamageService);
                simulationCoordinator.UnregisterSystem(autoWeaponManager);
                simulationCoordinator.UnregisterSystem(waveDirector);
                simulationCoordinator.UnregisterSystem(xpDraftService);
                simulationCoordinator.UnregisterSystem(surgeController);
            }

            if (runLifecycleController != null)
            {
                runLifecycleController.UnregisterResettable(runStateManager);
                runLifecycleController.UnregisterResettable(healthDamageService);
                runLifecycleController.UnregisterResettable(xpDraftService);
                runLifecycleController.UnregisterResettable(autoWeaponManager);
                runLifecycleController.UnregisterResettable(surgeController);
                runLifecycleController.UnregisterResettable(waveDirector);
                runLifecycleController.UnregisterResettable(enemySteering);
                runLifecycleController.UnregisterResettable(bossTelegraphVisual);
                runLifecycleController.UnregisterResettable(arenaMoodController);
            }

            isRegistered = false;
        }
    }
}
