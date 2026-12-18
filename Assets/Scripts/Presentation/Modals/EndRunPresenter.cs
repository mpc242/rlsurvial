using System;
using System.Collections.Generic;
using LastSpark.Core.Lifecycle;
using LastSpark.Core.Progression;
using LastSpark.Core.State;
using LastSpark.Feature.Combat;
using LastSpark.Feature.Surge;
using LastSpark.Feature.WaveAi;
using LastSpark.Foundation.Events;
using LastSpark.Foundation.Localization;
using LastSpark.Presentation.Audio;
using LastSpark.Presentation.Hud;
using UnityEngine;
using UnityEngine.UIElements;

namespace LastSpark.Presentation.Modals
{
    /// <summary>
    /// Summary entry describing one weapon's cumulative damage inside <c>EndRun_Screen</c>.
    /// </summary>
    public readonly struct WeaponDamageSummaryEntry
    {
        public readonly string WeaponId;
        public readonly string DisplayName;
        public readonly int TotalDamage;

        public WeaponDamageSummaryEntry(string weaponId, string displayName, int totalDamage)
        {
            WeaponId = weaponId ?? string.Empty;
            DisplayName = displayName ?? string.Empty;
            TotalDamage = totalDamage;
        }
    }

    /// <summary>
    /// Event-driven presenter for <c>EndRun_Screen</c> (<c>Victory</c> / <c>Defeat</c>):
    /// populates survival duration, level reached, kills, <c>totalClutchesCount</c>,
    /// 4-weapon damage breakdown (<see cref="AutoWeaponManager.GetWeaponDamageBreakdown"/>),
    /// and 1-click <c>Play Again</c> invoking <see cref="RunLifecycleController.ResetRun"/>
    /// (<c>Story 8-2</c>, <c>P-05</c>, <c>TR-ui-002</c>).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EndRunPresenter : MonoBehaviour, IRunLifecycleResettable
    {
        public const int MaxWeaponBreakdownRows = CombatHudPresenter.MaxLoadoutSlots;

        [Header("Optional Dependencies")]
        [SerializeField]
        private UIDocument uiDocument;

        [SerializeField]
        private RunStateManager runStateManager;

        [SerializeField]
        private RunLifecycleController runLifecycleController;

        [SerializeField]
        private XpDraftService xpDraftService;

        [SerializeField]
        private LastBreathSurgeController surgeController;

        [SerializeField]
        private AutoWeaponManager autoWeaponManager;

        [SerializeField]
        private WaveDirector waveDirector;

        private readonly WeaponDamageSummaryEntry[] breakdownEntries = new WeaponDamageSummaryEntry[MaxWeaponBreakdownRows];
        private readonly Label[] breakdownLabels = new Label[MaxWeaponBreakdownRows];

        private Label titleLabel;
        private Label timeLabel;
        private Label levelLabel;
        private Label killsLabel;
        private Label clutchesLabel;
        private Label breakdownHeaderLabel;
        private Button playAgainButton;
        private Button returnTitleButton;

        private IAudioService audioService;
        private RunStateManager subscribedStateManager;
        private RunLifecycleController registeredLifecycle;
        private bool busSubscribed;
        private bool languageSubscribed;

        private bool isShown;
        private bool isVictory;
        private string outcomeTitle = "DEFEAT";
        private string survivalTimeFormatted = "00:00 / 08:00";
        private int levelReached = 1;
        private int killCount;
        private int totalClutchesCount;
        private float trackedElapsedSeconds;
        private float trackedTargetSeconds = HudRatioCalculator.DefaultRunTargetDurationSeconds;

        public bool IsShown => isShown;
        public bool IsVictory => isVictory;
        public string OutcomeTitle => outcomeTitle;
        public string SurvivalTimeFormatted => survivalTimeFormatted;
        public int LevelReached => levelReached;
        public int KillCount => killCount;
        public int TotalClutchesCount => totalClutchesCount;
        public IReadOnlyList<WeaponDamageSummaryEntry> WeaponBreakdown => breakdownEntries;

        private void Awake()
        {
            ResolveDependencies();
            if (uiDocument != null && uiDocument.rootVisualElement != null)
            {
                BindRoot(uiDocument.rootVisualElement);
            }
        }

        private void OnEnable()
        {
            ResolveDependencies();
            if (uiDocument != null && uiDocument.rootVisualElement != null)
            {
                BindRoot(uiDocument.rootVisualElement);
            }
            else
            {
                RebindButtons();
            }

            Subscribe();
            SyncFromPhase(runStateManager != null ? runStateManager.CurrentPhase : RunPhase.Title);
        }

        private void OnDisable()
        {
            Unsubscribe();
            UnbindButtons();
        }

        private void OnDestroy()
        {
            Unsubscribe();
            UnbindButtons();
            if (registeredLifecycle != null)
            {
                registeredLifecycle.UnregisterResettable(this);
                registeredLifecycle = null;
            }
        }

        /// <summary>
        /// Programmatic injection for PlayMode tests or scene initialization.
        /// </summary>
        public void Configure(
            RunStateManager stateManager,
            RunLifecycleController lifecycle = null,
            XpDraftService draftService = null,
            LastBreathSurgeController surge = null,
            AutoWeaponManager weaponManager = null,
            WaveDirector director = null,
            IAudioService targetAudioService = null,
            UIDocument document = null)
        {
            runStateManager = stateManager;
            if (lifecycle != null) runLifecycleController = lifecycle;
            if (draftService != null) xpDraftService = draftService;
            if (surge != null) surgeController = surge;
            if (weaponManager != null) autoWeaponManager = weaponManager;
            if (director != null) waveDirector = director;
            if (targetAudioService != null) audioService = targetAudioService;
            if (document != null) uiDocument = document;

            ResolveDependencies();
            if (uiDocument != null && uiDocument.rootVisualElement != null)
            {
                BindRoot(uiDocument.rootVisualElement);
            }

            if (isActiveAndEnabled)
            {
                Subscribe();
                SyncFromPhase(runStateManager != null ? runStateManager.CurrentPhase : RunPhase.Title);
            }
        }

        /// <summary>
        /// Binds optional UI Toolkit labels and <c>#endrun-play-again-button</c>.
        /// </summary>
        public void BindRoot(VisualElement root)
        {
            UnbindButtons();
            if (root == null)
            {
                return;
            }

            titleLabel = root.Q<Label>("endrun-title-label");
            timeLabel = root.Q<Label>("endrun-time-label");
            levelLabel = root.Q<Label>("endrun-level-label");
            killsLabel = root.Q<Label>("endrun-kills-label");
            clutchesLabel = root.Q<Label>("endrun-clutches-label");
            breakdownHeaderLabel = root.Q<Label>("endrun-breakdown-header");
            playAgainButton = root.Q<Button>("endrun-play-again-button");
            returnTitleButton = root.Q<Button>("endrun-title-button");

            for (int i = 0; i < MaxWeaponBreakdownRows; i++)
            {
                breakdownLabels[i] = root.Q<Label>($"endrun-weapon-{i}");
            }

            if (playAgainButton != null) playAgainButton.clicked += HandlePlayAgainClicked;
            if (returnTitleButton != null) returnTitleButton.clicked += HandleReturnTitleClicked;

            ApplySummaryVisuals();
        }

        /// <summary>Executes 1-click Play Again: resets pools/systems via <see cref="RunLifecycleController.ResetRun"/> and resumes play.</summary>
        public void ClickPlayAgain() => HandlePlayAgainClicked();

        /// <summary>Returns to Title screen cleanly after resetting run pools.</summary>
        public void ClickReturnToTitle() => HandleReturnTitleClicked();

        /// <inheritdoc />
        public void OnRunReset()
        {
            isShown = false;
            isVictory = false;
            killCount = 0;
            trackedElapsedSeconds = 0f;
            trackedTargetSeconds = HudRatioCalculator.DefaultRunTargetDurationSeconds;
            survivalTimeFormatted = HudRatioCalculator.FormatSurvivalClock(0f, trackedTargetSeconds);
            levelReached = 1;
            totalClutchesCount = 0;
            for (int i = 0; i < MaxWeaponBreakdownRows; i++)
            {
                breakdownEntries[i] = default;
            }

            ApplySummaryVisuals();
        }

        private void HandlePlayAgainClicked()
        {
            audioService?.UnlockAudioContext();
            audioService?.PlaySfx(SfxCueId.UiClick);
            runLifecycleController?.ResetRun();
            runStateManager?.StartPlaying();
        }

        private void HandleReturnTitleClicked()
        {
            audioService?.PlaySfx(SfxCueId.UiClick);
            runLifecycleController?.ResetRun();
            runStateManager?.EnterTitle();
        }

        private void HandleEnemyKilled(EnemyKilledEvent evt)
        {
            killCount++;
        }

        private void HandleWaveClockUpdated(WaveClockUpdatedEvent evt)
        {
            trackedElapsedSeconds = Mathf.Max(0f, evt.ElapsedSeconds);
            trackedTargetSeconds = evt.TargetSeconds > 0f
                ? evt.TargetSeconds
                : HudRatioCalculator.DefaultRunTargetDurationSeconds;
        }

        private void HandlePhaseChanged(RunPhase phase)
        {
            SyncFromPhase(phase);
        }

        private void HandleRunResetEvent()
        {
            if (registeredLifecycle != null)
            {
                return;
            }

            OnRunReset();
        }

        private void SyncFromPhase(RunPhase phase)
        {
            if (phase != RunPhase.Victory && phase != RunPhase.Defeat)
            {
                isShown = false;
                return;
            }

            isShown = true;
            isVictory = phase == RunPhase.Victory;
            outcomeTitle = GameLocalization.EndRunOutcomeTitle(isVictory);

            float finalElapsed = waveDirector != null ? waveDirector.ElapsedSeconds : trackedElapsedSeconds;
            float finalTarget = waveDirector != null ? waveDirector.TargetDurationSeconds : trackedTargetSeconds;
            survivalTimeFormatted = HudRatioCalculator.FormatSurvivalClock(finalElapsed, finalTarget);
            levelReached = xpDraftService != null ? Mathf.Max(1, xpDraftService.CurrentLevel) : 1;
            totalClutchesCount = surgeController != null ? surgeController.TotalClutchesCount : 0;

            PopulateBreakdownEntries();
            ApplySummaryVisuals();
        }

        private void PopulateBreakdownEntries()
        {
            for (int i = 0; i < MaxWeaponBreakdownRows; i++)
            {
                breakdownEntries[i] = default;
            }

            if (autoWeaponManager == null)
            {
                return;
            }

            IReadOnlyDictionary<string, int> damageMap = autoWeaponManager.GetWeaponDamageBreakdown();
            IReadOnlyList<WeaponConfigSO> catalog = autoWeaponManager.WeaponCatalog;
            int writeIndex = 0;

            if (catalog != null)
            {
                for (int i = 0; i < catalog.Count && writeIndex < MaxWeaponBreakdownRows; i++)
                {
                    WeaponConfigSO cfg = catalog[i];
                    if (cfg == null)
                    {
                        continue;
                    }

                    int dmg = 0;
                    if (damageMap != null && damageMap.TryGetValue(cfg.WeaponId, out int recorded))
                    {
                        dmg = recorded;
                    }

                    breakdownEntries[writeIndex++] = new WeaponDamageSummaryEntry(cfg.WeaponId, cfg.DisplayName, dmg);
                }
            }
        }

        private void ApplySummaryVisuals()
        {
            if (isShown)
            {
                outcomeTitle = GameLocalization.EndRunOutcomeTitle(isVictory);
            }

            if (titleLabel != null) titleLabel.text = outcomeTitle;
            if (timeLabel != null) timeLabel.text = GameLocalization.EndRunTime(survivalTimeFormatted);
            if (levelLabel != null) levelLabel.text = GameLocalization.EndRunLevel(levelReached);
            if (killsLabel != null) killsLabel.text = GameLocalization.EndRunKills(killCount);
            if (clutchesLabel != null) clutchesLabel.text = GameLocalization.EndRunClutches(totalClutchesCount);
            if (breakdownHeaderLabel != null) breakdownHeaderLabel.text = GameLocalization.EndRunBreakdownHeader;
            if (playAgainButton != null) playAgainButton.text = GameLocalization.EndRunPlayAgain;
            if (returnTitleButton != null) returnTitleButton.text = GameLocalization.EndRunTitleButton;

            for (int i = 0; i < MaxWeaponBreakdownRows; i++)
            {
                if (breakdownLabels[i] == null)
                {
                    continue;
                }

                WeaponDamageSummaryEntry entry = breakdownEntries[i];
                breakdownLabels[i].text = string.IsNullOrEmpty(entry.WeaponId)
                    ? string.Empty
                    : $"{GameLocalization.GetItemDisplayName(entry.WeaponId, entry.DisplayName)}: {entry.TotalDamage}";
            }
        }

        private void HandleLanguageChanged(GameLanguage _)
        {
            ApplySummaryVisuals();
        }

        private void ResolveDependencies()
        {
            if (runStateManager == null) runStateManager = FindAnyObjectByType<RunStateManager>();
            if (runLifecycleController == null) runLifecycleController = FindAnyObjectByType<RunLifecycleController>();
            if (xpDraftService == null) xpDraftService = FindAnyObjectByType<XpDraftService>();
            if (surgeController == null) surgeController = FindAnyObjectByType<LastBreathSurgeController>();
            if (autoWeaponManager == null) autoWeaponManager = FindAnyObjectByType<AutoWeaponManager>();
            if (waveDirector == null) waveDirector = FindAnyObjectByType<WaveDirector>();
            if (audioService == null) audioService = FindAnyObjectByType<GameAudioDirector>();

            if (runLifecycleController != null && registeredLifecycle != runLifecycleController)
            {
                registeredLifecycle?.UnregisterResettable(this);
                runLifecycleController.RegisterResettable(this);
                registeredLifecycle = runLifecycleController;
            }
        }

        private void Subscribe()
        {
            if (runStateManager != null && subscribedStateManager != runStateManager)
            {
                if (subscribedStateManager != null)
                {
                    subscribedStateManager.OnPhaseChanged -= HandlePhaseChanged;
                }

                runStateManager.OnPhaseChanged += HandlePhaseChanged;
                subscribedStateManager = runStateManager;
            }

            if (!busSubscribed)
            {
                GameEventBus.OnEnemyKilled += HandleEnemyKilled;
                GameEventBus.OnWaveClockUpdated += HandleWaveClockUpdated;
                GameEventBus.OnRunReset += HandleRunResetEvent;
                busSubscribed = true;
            }

            if (!languageSubscribed)
            {
                GameLocalization.OnLanguageChanged += HandleLanguageChanged;
                languageSubscribed = true;
            }
        }

        private void Unsubscribe()
        {
            if (subscribedStateManager != null)
            {
                subscribedStateManager.OnPhaseChanged -= HandlePhaseChanged;
                subscribedStateManager = null;
            }

            if (busSubscribed)
            {
                GameEventBus.OnEnemyKilled -= HandleEnemyKilled;
                GameEventBus.OnWaveClockUpdated -= HandleWaveClockUpdated;
                GameEventBus.OnRunReset -= HandleRunResetEvent;
                busSubscribed = false;
            }

            if (languageSubscribed)
            {
                GameLocalization.OnLanguageChanged -= HandleLanguageChanged;
                languageSubscribed = false;
            }
        }

        private void RebindButtons()
        {
            UnbindButtons();
            if (playAgainButton != null) playAgainButton.clicked += HandlePlayAgainClicked;
            if (returnTitleButton != null) returnTitleButton.clicked += HandleReturnTitleClicked;
        }

        private void UnbindButtons()
        {
            if (playAgainButton != null) playAgainButton.clicked -= HandlePlayAgainClicked;
            if (returnTitleButton != null) returnTitleButton.clicked -= HandleReturnTitleClicked;
        }
    }
}
