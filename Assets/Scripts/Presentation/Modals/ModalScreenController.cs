using LastSpark.Core.Lifecycle;
using LastSpark.Core.State;
using LastSpark.Foundation.Localization;
using LastSpark.Presentation.Audio;
using UnityEngine;
using UnityEngine.UIElements;

namespace LastSpark.Presentation.Modals
{
    /// <summary>
    /// Top-level Presentation screen router derived deterministically from <see cref="RunStateManager.CurrentPhase"/>,
    /// enforcing strict modal precedence <c>EndRun &gt; Draft &gt; Pause &gt; HUD_Combat</c>
    /// and wiring 1-click <c>Title Play</c> plus Pause (<c>Resume</c>, <c>Restart</c>, <c>SetAudioMuted</c>)
    /// actions (<c>Story 8-2</c>, <c>TR-ui-002</c>, <c>P-04</c>, <c>P-05</c>, <c>ADR-0003</c>, <c>ADR-0005</c>).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ModalScreenController : MonoBehaviour, IRunLifecycleResettable
    {
        public enum ActiveUiScreen
        {
            Title = 0,
            CombatHud = 1,
            DraftModal = 2,
            PauseModal = 3,
            EndRunScreen = 4,
            LoadingScreen = 5
        }

        /// <summary>Default unscaled loading progress duration when launching from Title (<c>1.15s</c>).</summary>
        public const float DefaultLoadingDurationSeconds = 1.15f;

        [Header("Optional Dependencies")]
        [SerializeField]
        private UIDocument uiDocument;

        [SerializeField]
        private RunStateManager runStateManager;

        [SerializeField]
        private RunLifecycleController runLifecycleController;

        [SerializeField]
        private GameAudioDirector audioDirector;

        [Header("Loading Transition")]
        [SerializeField, Min(0f)]
        private float loadingTransitionDuration = DefaultLoadingDurationSeconds;

        private IAudioService audioService;
        private IAudioService subscribedAudioService;
        private RunStateManager subscribedStateManager;
        private RunLifecycleController registeredLifecycle;

        private VisualElement titleScreenRoot;
        private VisualElement loadingScreenRoot;
        private VisualElement combatHudRoot;
        private VisualElement draftModalRoot;
        private VisualElement pauseModalRoot;
        private VisualElement endRunScreenRoot;

        private Button titlePlayButton;
        private Button titleAudioButton;
        private Label titleAudioLabel;
        private Button titleLanguageButton;
        private Label titleLanguageLabel;
        private Label titleControlsLabel;
        private Label loadingTitleLabel;
        private Label loadingTipLabel;
        private Label pauseHeaderLabel;
        private Button pauseResumeButton;
        private Button pauseRestartButton;
        private Button pauseAudioButton;
        private Button pauseTitleButton;
        private Label pauseAudioLabel;
        private bool languageSubscribed;

        private VisualElement loadingBarFill;
        private Label loadingPercentLabel;
        private readonly Label[] loadingDots = new Label[3];

        private ActiveUiScreen activeScreen = ActiveUiScreen.Title;
        private bool isLoadingTransitionActive;
        private float loadingElapsed;
        private int lastDisplayedPercent = -1;

        /// <summary>Currently visible primary UI screen.</summary>
        public ActiveUiScreen CurrentScreen => activeScreen;
        public bool IsTitleVisible => activeScreen == ActiveUiScreen.Title;
        public bool IsLoadingVisible => activeScreen == ActiveUiScreen.LoadingScreen;
        public bool IsCombatHudVisible =>
            activeScreen != ActiveUiScreen.Title &&
            activeScreen != ActiveUiScreen.LoadingScreen &&
            activeScreen != ActiveUiScreen.EndRunScreen;
        public bool IsDraftVisible => activeScreen == ActiveUiScreen.DraftModal;
        public bool IsPauseVisible => activeScreen == ActiveUiScreen.PauseModal;
        public bool IsEndRunVisible => activeScreen == ActiveUiScreen.EndRunScreen;

        /// <summary>Normalized <c>[0, 1]</c> progress of the active loading bar transition.</summary>
        public float LoadingProgress01 =>
            isLoadingTransitionActive && loadingTransitionDuration > 0f
                ? Mathf.Clamp01(loadingElapsed / loadingTransitionDuration)
                : (activeScreen == ActiveUiScreen.CombatHud ? 1f : 0f);

        /// <summary>Active audio service bound to Title unlock &amp; Pause mute button.</summary>
        public IAudioService AudioService => audioService;

        private void Awake()
        {
            EnsureAudioService();
            ResolveDependencies();
            if (uiDocument != null && uiDocument.rootVisualElement != null)
            {
                BindRoot(uiDocument.rootVisualElement);
            }
        }

        private void OnEnable()
        {
            EnsureAudioService();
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

        private void Update()
        {
            if (isLoadingTransitionActive)
            {
                TickLoadingTransition(Mathf.Min(Time.unscaledDeltaTime, 0.05f));
            }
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
            IAudioService targetAudioService = null,
            UIDocument document = null)
        {
            runStateManager = stateManager;
            if (lifecycle != null) runLifecycleController = lifecycle;
            if (targetAudioService != null)
            {
                audioService = targetAudioService;
            }

            if (document != null) uiDocument = document;

            EnsureAudioService();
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
        /// Binds optional UI Toolkit screen containers and interactive buttons.
        /// </summary>
        public void BindRoot(VisualElement root)
        {
            UnbindButtons();
            if (root == null)
            {
                return;
            }

            titleScreenRoot = root.Q<VisualElement>("title-screen");
            loadingScreenRoot = root.Q<VisualElement>("loading-screen");
            combatHudRoot = root.Q<VisualElement>("hud-combat");
            draftModalRoot = root.Q<VisualElement>("draft-modal");
            pauseModalRoot = root.Q<VisualElement>("pause-modal");
            endRunScreenRoot = root.Q<VisualElement>("endrun-screen");

            titlePlayButton = root.Q<Button>("title-play-button");
            titleAudioButton = root.Q<Button>("title-audio-button");
            titleAudioLabel = root.Q<Label>("title-audio-label");
            titleLanguageButton = root.Q<Button>("title-lang-button");
            titleLanguageLabel = root.Q<Label>("title-lang-label");
            titleControlsLabel = root.Q<Label>("title-controls-label");
            loadingTitleLabel = root.Q<Label>("loading-title-label");
            loadingTipLabel = root.Q<Label>("loading-tip-label");
            pauseHeaderLabel = root.Q<Label>("pause-header-label");
            pauseResumeButton = root.Q<Button>("pause-resume-button");
            pauseRestartButton = root.Q<Button>("pause-restart-button");
            pauseAudioButton = root.Q<Button>("pause-audio-button");
            pauseTitleButton = root.Q<Button>("pause-title-button");
            pauseAudioLabel = root.Q<Label>("pause-audio-label");

            loadingBarFill = root.Q<VisualElement>("loading-bar-fill");
            loadingPercentLabel = root.Q<Label>("loading-percent-label");
            loadingDots[0] = root.Q<Label>("loading-dot-0");
            loadingDots[1] = root.Q<Label>("loading-dot-1");
            loadingDots[2] = root.Q<Label>("loading-dot-2");

            if (titleScreenRoot != null) titleScreenRoot.RegisterCallback<PointerDownEvent>(HandleTitleSurfacePointerDown);
            if (titlePlayButton != null) titlePlayButton.clicked += HandleTitlePlayClicked;
            if (titleAudioButton != null) titleAudioButton.clicked += HandleAudioMuteClicked;
            if (titleLanguageButton != null) titleLanguageButton.clicked += HandleTitleLanguageClicked;
            if (pauseResumeButton != null) pauseResumeButton.clicked += HandlePauseResumeClicked;
            if (pauseRestartButton != null) pauseRestartButton.clicked += HandlePauseRestartClicked;
            if (pauseAudioButton != null) pauseAudioButton.clicked += HandleAudioMuteClicked;
            if (pauseTitleButton != null) pauseTitleButton.clicked += HandlePauseTitleClicked;

            ApplyScreenVisibility();
            RefreshLocalizedTexts();
        }

        /// <summary>
        /// Starts a fresh gameplay run in 1 click from Title screen (via animated Loading screen when wired)
        /// and unlocks WebGL WebAudio context.
        /// </summary>
        public void ClickTitlePlay() => HandleTitlePlayClicked();

        /// <summary>Toggles <see cref="IAudioService.SetAudioMuted"/> cleanly from Title screen.</summary>
        public void ClickTitleAudioMute() => HandleAudioMuteClicked();

        /// <summary>Toggles game language between English (default) and Vietnamese from Title screen.</summary>
        public void ClickTitleLanguageToggle() => HandleTitleLanguageClicked();

        /// <summary>Advances the animated loading bar and 3-dot wave deterministically (intended for tests).</summary>
        public void TickLoadingTransition(float unscaledDeltaTime)
        {
            if (!isLoadingTransitionActive)
            {
                return;
            }

            if (!float.IsNaN(unscaledDeltaTime) && !float.IsInfinity(unscaledDeltaTime) && unscaledDeltaTime > 0f)
            {
                loadingElapsed += unscaledDeltaTime;
            }

            float duration = Mathf.Max(0.05f, loadingTransitionDuration);
            float progress = Mathf.Clamp01(loadingElapsed / duration);

            UpdateLoadingVisuals(progress, Time.unscaledTime + loadingElapsed);

            if (progress >= 1f)
            {
                FinishLoadingTransition();
            }
        }

        /// <summary>Completes an active loading screen transition immediately into active gameplay.</summary>
        public void CompleteLoadingImmediately()
        {
            if (!isLoadingTransitionActive)
            {
                return;
            }

            UpdateLoadingVisuals(1f, Time.unscaledTime);
            FinishLoadingTransition();
        }

        /// <summary>Resumes combat from Pause modal.</summary>
        public void ClickPauseResume() => HandlePauseResumeClicked();

        /// <summary>Restarts run cleanly from Pause modal via <see cref="RunLifecycleController.ResetRun"/>.</summary>
        public void ClickPauseRestart() => HandlePauseRestartClicked();

        /// <summary>Toggles <see cref="IAudioService.SetAudioMuted"/> cleanly from Pause modal.</summary>
        public void ClickPauseAudioMute() => HandleAudioMuteClicked();

        /// <summary>Returns from Pause modal to Title screen after resetting run pools.</summary>
        public void ClickPauseReturnToTitle() => HandlePauseTitleClicked();

        /// <inheritdoc />
        public void OnRunReset()
        {
            audioService?.ResetAudioState();
            RefreshAudioLabels();
            if (!isLoadingTransitionActive)
            {
                SyncFromPhase(runStateManager != null ? runStateManager.CurrentPhase : RunPhase.Title);
            }
        }

        private void HandleTitlePlayClicked()
        {
            if (isLoadingTransitionActive)
            {
                return;
            }

            audioService?.UnlockAudioContext();
            audioService?.PlaySfx(SfxCueId.UiClick);

            if (loadingScreenRoot != null && loadingTransitionDuration > 0.01f)
            {
                isLoadingTransitionActive = true;
                loadingElapsed = 0f;
                lastDisplayedPercent = -1;
                activeScreen = ActiveUiScreen.LoadingScreen;
                ApplyScreenVisibility();
                UpdateLoadingVisuals(0f, Time.unscaledTime);
                return;
            }

            runLifecycleController?.ResetRun();
            runStateManager?.StartPlaying();
        }

        private void FinishLoadingTransition()
        {
            isLoadingTransitionActive = false;
            loadingElapsed = 0f;
            runLifecycleController?.ResetRun();
            runStateManager?.StartPlaying();
            SyncFromPhase(runStateManager != null ? runStateManager.CurrentPhase : RunPhase.Playing);
        }

        private void HandlePauseResumeClicked()
        {
            if (runStateManager == null || runStateManager.CurrentPhase != RunPhase.Paused)
            {
                return;
            }

            audioService?.PlaySfx(SfxCueId.UiClick);
            runStateManager.TogglePause();
        }

        private void HandlePauseRestartClicked()
        {
            isLoadingTransitionActive = false;
            audioService?.UnlockAudioContext();
            audioService?.PlaySfx(SfxCueId.UiClick);
            runLifecycleController?.ResetRun();
            runStateManager?.StartPlaying();
        }

        private void HandleAudioMuteClicked()
        {
            EnsureAudioService();
            audioService.UnlockAudioContext();
            audioService.ToggleMute();
            audioService.PlaySfx(SfxCueId.UiClick);
            RefreshAudioLabels();
        }

        private void HandleTitleLanguageClicked()
        {
            EnsureAudioService();
            audioService.UnlockAudioContext();
            GameLocalization.ToggleLanguage();
            audioService.PlaySfx(SfxCueId.UiClick);
            RefreshLocalizedTexts();
        }

        private void HandleLanguageChanged(GameLanguage _)
        {
            RefreshLocalizedTexts();
        }

        private void HandleTitleSurfacePointerDown(PointerDownEvent _)
        {
            EnsureAudioService();
            audioService.UnlockAudioContext();
        }

        private void HandleAudioMuteChanged(bool _)
        {
            RefreshAudioLabels();
        }

        private void HandlePauseTitleClicked()
        {
            isLoadingTransitionActive = false;
            audioService?.PlaySfx(SfxCueId.UiClick);
            runLifecycleController?.ResetRun();
            runStateManager?.EnterTitle();
        }

        private void HandlePhaseChanged(RunPhase newPhase)
        {
            if (isLoadingTransitionActive && newPhase == RunPhase.Title)
            {
                return;
            }

            isLoadingTransitionActive = false;
            SyncFromPhase(newPhase);
        }

        private void SyncFromPhase(RunPhase phase)
        {
            if (isLoadingTransitionActive)
            {
                activeScreen = ActiveUiScreen.LoadingScreen;
                ApplyScreenVisibility();
                return;
            }

            switch (phase)
            {
                case RunPhase.Title:
                    activeScreen = ActiveUiScreen.Title;
                    break;
                case RunPhase.Drafting:
                    activeScreen = ActiveUiScreen.DraftModal;
                    break;
                case RunPhase.Paused:
                    activeScreen = ActiveUiScreen.PauseModal;
                    break;
                case RunPhase.Victory:
                case RunPhase.Defeat:
                    activeScreen = ActiveUiScreen.EndRunScreen;
                    break;
                default:
                    activeScreen = ActiveUiScreen.CombatHud;
                    break;
            }

            ApplyScreenVisibility();
        }

        private void ApplyScreenVisibility()
        {
            SetVisible(titleScreenRoot, activeScreen == ActiveUiScreen.Title);
            SetVisible(loadingScreenRoot, activeScreen == ActiveUiScreen.LoadingScreen);
            SetVisible(combatHudRoot,
                activeScreen != ActiveUiScreen.Title &&
                activeScreen != ActiveUiScreen.LoadingScreen &&
                activeScreen != ActiveUiScreen.EndRunScreen);
            SetVisible(draftModalRoot, activeScreen == ActiveUiScreen.DraftModal);
            SetVisible(pauseModalRoot, activeScreen == ActiveUiScreen.PauseModal);
            SetVisible(endRunScreenRoot, activeScreen == ActiveUiScreen.EndRunScreen);
        }

        private void UpdateLoadingVisuals(float progress01, float animTime)
        {
            float clamped = Mathf.Clamp01(progress01);
            if (loadingBarFill != null)
            {
                loadingBarFill.style.width = Length.Percent(clamped * 100f);
            }

            int percent = Mathf.RoundToInt(clamped * 100f);
            if (loadingPercentLabel != null && percent != lastDisplayedPercent)
            {
                lastDisplayedPercent = percent;
                loadingPercentLabel.text = percent + "%";
            }

            for (int i = 0; i < loadingDots.Length; i++)
            {
                Label dot = loadingDots[i];
                if (dot == null)
                {
                    continue;
                }

                float phase = animTime * 8.5f - (i * 0.95f);
                float wave01 = 0.5f + 0.5f * Mathf.Sin(phase);
                dot.style.translate = new StyleTranslate(new Translate(0f, -wave01 * 7f, 0f));
                dot.style.opacity = 0.38f + (0.62f * wave01);
            }
        }

        private void RefreshLocalizedTexts()
        {
            if (titlePlayButton != null) titlePlayButton.text = GameLocalization.TitlePlay;
            if (titleControlsLabel != null) titleControlsLabel.text = GameLocalization.TitleControlsHint;
            if (loadingTitleLabel != null) loadingTitleLabel.text = GameLocalization.LoadingTitle;
            if (loadingTipLabel != null) loadingTipLabel.text = GameLocalization.LoadingTip;
            if (pauseHeaderLabel != null) pauseHeaderLabel.text = GameLocalization.PauseHeader;
            if (pauseResumeButton != null) pauseResumeButton.text = GameLocalization.PauseResume;
            if (pauseRestartButton != null) pauseRestartButton.text = GameLocalization.PauseRestart;
            if (pauseTitleButton != null) pauseTitleButton.text = GameLocalization.PauseTitleScreen;

            string langText = GameLocalization.LanguageButtonLabel;
            if (titleLanguageLabel != null)
            {
                titleLanguageLabel.text = langText;
            }
            else if (titleLanguageButton != null)
            {
                titleLanguageButton.text = langText;
            }

            RefreshAudioLabels();
        }

        private void RefreshAudioLabels()
        {
            string text = GameLocalization.AudioToggle(audioService != null && audioService.IsMuted);
            if (pauseAudioLabel != null)
            {
                pauseAudioLabel.text = text;
            }
            else if (pauseAudioButton != null)
            {
                pauseAudioButton.text = text;
            }

            if (titleAudioLabel != null)
            {
                titleAudioLabel.text = text;
            }
            else if (titleAudioButton != null)
            {
                titleAudioButton.text = text;
            }
        }

        private static void SetVisible(VisualElement element, bool visible)
        {
            if (element != null)
            {
                element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        private void EnsureAudioService()
        {
            if (audioService == null)
            {
                if (audioDirector == null)
                {
                    audioDirector = FindAnyObjectByType<GameAudioDirector>();
                }

                audioService = audioDirector != null
                    ? (IAudioService)audioDirector
                    : new AudioMuteService(applyToAudioListener: true, persistToPlayerPrefs: false);
            }
        }

        private void ResolveDependencies()
        {
            if (runStateManager == null) runStateManager = FindAnyObjectByType<RunStateManager>();
            if (runLifecycleController == null) runLifecycleController = FindAnyObjectByType<RunLifecycleController>();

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

            if (audioService != null && !ReferenceEquals(subscribedAudioService, audioService))
            {
                if (subscribedAudioService != null)
                {
                    subscribedAudioService.OnMuteChanged -= HandleAudioMuteChanged;
                }

                audioService.OnMuteChanged += HandleAudioMuteChanged;
                subscribedAudioService = audioService;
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

            if (subscribedAudioService != null)
            {
                subscribedAudioService.OnMuteChanged -= HandleAudioMuteChanged;
                subscribedAudioService = null;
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
            if (titleScreenRoot != null) titleScreenRoot.RegisterCallback<PointerDownEvent>(HandleTitleSurfacePointerDown);
            if (titlePlayButton != null) titlePlayButton.clicked += HandleTitlePlayClicked;
            if (titleAudioButton != null) titleAudioButton.clicked += HandleAudioMuteClicked;
            if (titleLanguageButton != null) titleLanguageButton.clicked += HandleTitleLanguageClicked;
            if (pauseResumeButton != null) pauseResumeButton.clicked += HandlePauseResumeClicked;
            if (pauseRestartButton != null) pauseRestartButton.clicked += HandlePauseRestartClicked;
            if (pauseAudioButton != null) pauseAudioButton.clicked += HandleAudioMuteClicked;
            if (pauseTitleButton != null) pauseTitleButton.clicked += HandlePauseTitleClicked;
        }

        private void UnbindButtons()
        {
            if (titleScreenRoot != null) titleScreenRoot.UnregisterCallback<PointerDownEvent>(HandleTitleSurfacePointerDown);
            if (titlePlayButton != null) titlePlayButton.clicked -= HandleTitlePlayClicked;
            if (titleAudioButton != null) titleAudioButton.clicked -= HandleAudioMuteClicked;
            if (titleLanguageButton != null) titleLanguageButton.clicked -= HandleTitleLanguageClicked;
            if (pauseResumeButton != null) pauseResumeButton.clicked -= HandlePauseResumeClicked;
            if (pauseRestartButton != null) pauseRestartButton.clicked -= HandlePauseRestartClicked;
            if (pauseAudioButton != null) pauseAudioButton.clicked -= HandleAudioMuteClicked;
            if (pauseTitleButton != null) pauseTitleButton.clicked -= HandlePauseTitleClicked;
        }
    }
}
