using System;
using System.Collections.Generic;
using LastSpark.Core.Health;
using LastSpark.Core.Lifecycle;
using LastSpark.Core.Progression;
using LastSpark.Core.State;
using LastSpark.Feature.Combat;
using LastSpark.Feature.Surge;
using LastSpark.Foundation.Events;
using LastSpark.Foundation.Localization;
using UnityEngine;
using UnityEngine.UIElements;

namespace LastSpark.Presentation.Hud
{
    /// <summary>
    /// Snapshot struct describing one slot inside the HUD <c>4+4</c> weapon/passive loadout grid.
    /// </summary>
    public readonly struct HudLoadoutSlotState
    {
        public readonly bool IsOccupied;
        public readonly string DisplayCode;
        public readonly int Level;

        public HudLoadoutSlotState(bool isOccupied, string displayCode, int level)
        {
            IsOccupied = isOccupied;
            DisplayCode = displayCode ?? string.Empty;
            Level = level;
        }
    }

    /// <summary>
    /// Strictly event-driven Presentation presenter driving the Combat HUD
    /// (<c>XP Bar</c>, <c>HP Bar + 30% Notch + #FFF3B0 Shield</c>, <c>Surge Badge</c>,
    /// <c>4+4 Grid</c>, <c>08:00 Clock</c>, <c>Boss HP Bar</c>, <c>Kills</c>, and <c>Pause</c> button)
    /// from <see cref="GameEventBus"/> without per-frame <c>Update()</c> polling or layout rebuilds
    /// (<c>Story 8-2</c>, <c>TR-ui-001</c>, <c>ADR-0003</c>, <c>ADR-0004</c>).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CombatHudPresenter : MonoBehaviour, IRunLifecycleResettable
    {
        public const int MaxLoadoutSlots = 4;

        [Header("Optional Dependencies")]
        [SerializeField]
        private UIDocument uiDocument;

        [SerializeField]
        private RunStateManager runStateManager;

        [SerializeField]
        private RunLifecycleController runLifecycleController;

        [SerializeField]
        private AutoWeaponManager autoWeaponManager;

        [SerializeField]
        private XpDraftService xpDraftService;

        [SerializeField]
        private HealthDamageService healthDamageService;

        [SerializeField]
        private LastBreathSurgeController surgeController;

        private const int MaxSlotPips = AutoWeaponManager.MaxUpgradeLevel;

        private readonly HudLoadoutSlotState[] weaponSlotStates = new HudLoadoutSlotState[MaxLoadoutSlots];
        private readonly HudLoadoutSlotState[] passiveSlotStates = new HudLoadoutSlotState[MaxLoadoutSlots];
        private readonly Label[] weaponSlotLabels = new Label[MaxLoadoutSlots];
        private readonly VisualElement[] weaponSlotBoxes = new VisualElement[MaxLoadoutSlots];
        private readonly VisualElement[,] weaponSlotPips = new VisualElement[MaxLoadoutSlots, MaxSlotPips];
        private readonly Label[] passiveSlotLabels = new Label[MaxLoadoutSlots];
        private readonly VisualElement[] passiveSlotBoxes = new VisualElement[MaxLoadoutSlots];
        private readonly VisualElement[,] passiveSlotPips = new VisualElement[MaxLoadoutSlots, MaxSlotPips];

        private VisualElement boundRoot;
        private VisualElement hudContainer;
        private VisualElement xpBarFill;
        private Label xpLevelLabel;
        private VisualElement hpBarFill;
        private VisualElement hpShieldFrame;
        private VisualElement lowHpVignette;
        private Label hpLabel;
        private VisualElement surgeBadge;
        private VisualElement surgeCooldownFill;
        private Label surgeBadgeLabel;
        private Label waveTimerLabel;
        private VisualElement bossHpBar;
        private VisualElement bossHpFill;
        private Label bossHpLabel;
        private VisualElement bossDialogueBanner;
        private VisualElement bossDialogueIcon;
        private Label bossDialogueSpeakerLabel;
        private Label bossDialogueTextLabel;
        private Label killCounterLabel;
        private Button pauseButton;

        private RunLifecycleController registeredLifecycle;
        private AutoWeaponManager subscribedWeaponManager;
        private bool busSubscribed;

        private int currentHp = HealthDamageService.DefaultBasePlayerHp;
        private int maxHp = HealthDamageService.DefaultBasePlayerHp;
        private float hpRatio = 1f;
        private bool isLowHp;
        private bool isShielded;
        private int currentXp;
        private int xpToNextLevel = 15;
        private int currentLevel = 1;
        private float xpRatio;
        private SurgeState surgeState = SurgeState.Ready;
        private SurgeState lastObservedControllerState = SurgeState.Ready;
        private SurgeState lastFormattedSurgeState = SurgeState.Ready;
        private int lastSurgeDisplayBucket = -1;
        private float surgeRemainingTime;
        private float surgeCooldownRatio;
        private string surgeCountdownText = "READY";
        private string formattedWaveClock = "00:00 / 08:00";
        private float elapsedWaveSeconds;
        private float targetWaveSeconds = HudRatioCalculator.DefaultRunTargetDurationSeconds;
        private bool isBossBarVisible;
        private int bossPhase = 1;
        private float bossHpRatio = 1f;
        private float bossCurrentHp;
        private float bossMaxHp = 1f;
        private bool isBossDialogueVisible;
        private bool isBossDialogueEnraged;
        private string bossDialogueSpeaker = "LORD OF SHADOWS";
        private string bossDialogueText = string.Empty;
        private float bossDialogueRemainingSeconds;
        private int killCount;
        private bool languageSubscribed;

        public int CurrentHp => currentHp;
        public int MaxHp => maxHp;
        public float HpRatio => hpRatio;
        public bool IsLowHp => isLowHp;
        public bool IsShielded => isShielded;
        public int CurrentXp => currentXp;
        public int XpToNextLevel => xpToNextLevel;
        public int CurrentLevel => currentLevel;
        public float XpRatio => xpRatio;
        public SurgeState CurrentSurgeState => surgeState;
        public float SurgeCooldownRatio => surgeCooldownRatio;
        public string SurgeCountdownText => surgeCountdownText;
        public string FormattedWaveClock => formattedWaveClock;
        public float ElapsedWaveSeconds => elapsedWaveSeconds;
        public float TargetWaveSeconds => targetWaveSeconds;
        public bool IsBossBarVisible => isBossBarVisible;
        public int BossPhase => bossPhase;
        public float BossHpRatio => bossHpRatio;
        public bool IsBossDialogueVisible => isBossDialogueVisible;
        public string BossDialogueText => bossDialogueText;
        public int KillCount => killCount;
        public IReadOnlyList<HudLoadoutSlotState> WeaponSlotStates => weaponSlotStates;
        public IReadOnlyList<HudLoadoutSlotState> PassiveSlotStates => passiveSlotStates;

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
            else if (boundRoot != null)
            {
                RebindPauseButton();
            }

            Subscribe();
            RefreshFromCurrentState();
        }

        private void OnDisable()
        {
            Unsubscribe();
            UnbindPauseButton();
        }

        private void Update()
        {
            SyncLiveSurgeCountdown();
            TickBossDialogueTimer(Time.deltaTime);
        }

        private void TickBossDialogueTimer(float dt)
        {
            if (!isBossDialogueVisible || dt <= 0f)
            {
                return;
            }

            if (runStateManager != null && !runStateManager.IsPlaying)
            {
                return;
            }

            bossDialogueRemainingSeconds -= dt;
            if (bossDialogueRemainingSeconds <= 0f)
            {
                isBossDialogueVisible = false;
                bossDialogueRemainingSeconds = 0f;
                ApplyBossDialogueVisuals();
            }
        }

        /// <summary>
        /// Synchronizes the Surge horizontal bar fill and centered countdown label from the live
        /// <see cref="LastBreathSurgeController"/> timers while Active or on Cooldown.
        /// </summary>
        public void SyncLiveSurgeCountdown()
        {
            if (surgeController == null)
            {
                return;
            }

            SurgeState liveState = surgeController.CurrentState;
            if (liveState != SurgeState.Active &&
                liveState != SurgeState.Cooldown &&
                liveState == lastObservedControllerState)
            {
                return;
            }

            lastObservedControllerState = liveState;
            float remaining = liveState == SurgeState.Active
                ? surgeController.OverloadRemainingTimer
                : (liveState == SurgeState.Cooldown ? surgeController.CooldownRemainingTimer : 0f);

            UpdateSurgeSnapshotAndVisuals(liveState, remaining);
        }

        private void OnDestroy()
        {
            Unsubscribe();
            UnbindPauseButton();
            if (registeredLifecycle != null)
            {
                registeredLifecycle.UnregisterResettable(this);
                registeredLifecycle = null;
            }
        }

        /// <summary>
        /// Programmatic injection for PlayMode tests or scene bootstrappers.
        /// </summary>
        public void Configure(
            RunStateManager stateManager,
            RunLifecycleController lifecycle = null,
            AutoWeaponManager weaponManager = null,
            XpDraftService draftService = null,
            HealthDamageService healthService = null,
            LastBreathSurgeController surge = null,
            UIDocument document = null)
        {
            runStateManager = stateManager;
            if (lifecycle != null) runLifecycleController = lifecycle;
            if (weaponManager != null) autoWeaponManager = weaponManager;
            if (draftService != null) xpDraftService = draftService;
            if (healthService != null) healthDamageService = healthService;
            if (surge != null) surgeController = surge;
            if (document != null) uiDocument = document;

            ResolveDependencies();
            if (uiDocument != null && uiDocument.rootVisualElement != null)
            {
                BindRoot(uiDocument.rootVisualElement);
            }

            if (isActiveAndEnabled)
            {
                Subscribe();
                RefreshFromCurrentState();
            }
        }

        /// <summary>
        /// Binds optional UI Toolkit elements by deterministic names (<c>#hud-combat</c>, <c>#xp-bar-fill</c>, etc.),
        /// applying <see cref="PickingMode.Ignore"/> on root/backdrop elements per ADR-0004.
        /// </summary>
        public void BindRoot(VisualElement root)
        {
            UnbindPauseButton();
            boundRoot = root;
            if (root == null)
            {
                return;
            }

            hudContainer = root.Q<VisualElement>("hud-combat");
            if (hudContainer != null)
            {
                hudContainer.pickingMode = PickingMode.Ignore;
                SetChildrenPickingIgnore(hudContainer);
            }

            xpBarFill = root.Q<VisualElement>("xp-bar-fill");
            xpLevelLabel = root.Q<Label>("xp-level-label");
            hpBarFill = root.Q<VisualElement>("hp-bar-fill");
            hpShieldFrame = root.Q<VisualElement>("hp-shield-frame");
            lowHpVignette = root.Q<VisualElement>("low-hp-vignette");
            hpLabel = root.Q<Label>("hp-label");
            surgeBadge = root.Q<VisualElement>("surge-badge");
            surgeCooldownFill = root.Q<VisualElement>("surge-cooldown-fill");
            surgeBadgeLabel = root.Q<Label>("surge-badge-label");
            waveTimerLabel = root.Q<Label>("wave-timer");
            bossHpBar = root.Q<VisualElement>("boss-hp-bar");
            bossHpFill = root.Q<VisualElement>("boss-hp-fill");
            bossHpLabel = root.Q<Label>("boss-hp-label");
            bossDialogueBanner = root.Q<VisualElement>("boss-dialogue-banner");
            bossDialogueIcon = root.Q<VisualElement>("boss-dialogue-icon");
            bossDialogueSpeakerLabel = root.Q<Label>("boss-dialogue-speaker");
            bossDialogueTextLabel = root.Q<Label>("boss-dialogue-text");
            killCounterLabel = root.Q<Label>("kill-counter");
            pauseButton = root.Q<Button>("pause-button");

            if (pauseButton != null)
            {
                pauseButton.pickingMode = PickingMode.Position;
                pauseButton.clicked += HandlePauseButtonClicked;
            }

            for (int i = 0; i < MaxLoadoutSlots; i++)
            {
                weaponSlotBoxes[i] = root.Q<VisualElement>($"weapon-slot-{i}");
                weaponSlotLabels[i] = root.Q<Label>($"weapon-slot-label-{i}");
                passiveSlotBoxes[i] = root.Q<VisualElement>($"passive-slot-{i}");
                passiveSlotLabels[i] = root.Q<Label>($"passive-slot-label-{i}");

                for (int p = 0; p < MaxSlotPips; p++)
                {
                    weaponSlotPips[i, p] = root.Q<VisualElement>($"weapon-slot-pip-{i}-{p}");
                    passiveSlotPips[i, p] = root.Q<VisualElement>($"passive-slot-pip-{i}-{p}");
                }
            }

            ApplyAllVisualStates();
        }

        /// <summary>
        /// Triggers Pause menu toggle via HUD Pause button click.
        /// </summary>
        public void ClickPauseButton()
        {
            HandlePauseButtonClicked();
        }

        /// <inheritdoc />
        public void OnRunReset()
        {
            isBossBarVisible = false;
            bossPhase = 1;
            bossCurrentHp = 0f;
            bossMaxHp = 1f;
            bossHpRatio = 1f;
            isBossDialogueVisible = false;
            isBossDialogueEnraged = false;
            bossDialogueText = string.Empty;
            bossDialogueRemainingSeconds = 0f;
            killCount = 0;
            elapsedWaveSeconds = 0f;
            targetWaveSeconds = HudRatioCalculator.DefaultRunTargetDurationSeconds;
            formattedWaveClock = HudRatioCalculator.FormatSurvivalClock(0f, targetWaveSeconds);
            isShielded = false;
            surgeState = SurgeState.Ready;
            lastObservedControllerState = surgeController != null ? surgeController.CurrentState : SurgeState.Ready;
            lastFormattedSurgeState = SurgeState.Ready;
            lastSurgeDisplayBucket = -1;
            surgeRemainingTime = 0f;
            surgeCooldownRatio = 0f;
            surgeCountdownText = GameLocalization.SurgeReady;
            RefreshFromCurrentState();
        }

        private void HandlePauseButtonClicked()
        {
            runStateManager?.TogglePause();
        }

        private void HandleHpChanged(HpChangedEvent evt)
        {
            currentHp = Mathf.Max(0, evt.CurrentHp);
            maxHp = Mathf.Max(0, evt.MaxHp);
            hpRatio = HudRatioCalculator.ComputeHpFillRatio(currentHp, maxHp);
            isLowHp = HudRatioCalculator.IsAtOrBelowSurgeThreshold(currentHp, maxHp);
            ApplyHpVisuals();
        }

        private void HandleShieldChanged(ShieldChangedEvent evt)
        {
            isShielded = evt.HasShield || evt.ActiveShield > 0;
            ApplyHpVisuals();
        }

        private void HandleXpChanged(XpChangedEvent evt)
        {
            currentXp = Mathf.Max(0, evt.CurrentXp);
            xpToNextLevel = Mathf.Max(0, evt.XpToNextLevel);
            currentLevel = Mathf.Max(1, evt.CurrentLevel);
            xpRatio = HudRatioCalculator.ComputeXpFillRatio(currentXp, xpToNextLevel);
            ApplyXpVisuals();
        }

        private void HandleSurgeStateChanged(SurgeStateChangedEvent evt)
        {
            if (surgeController != null)
            {
                lastObservedControllerState = surgeController.CurrentState;
            }

            UpdateSurgeSnapshotAndVisuals(evt.CurrentState, evt.RemainingTime);
        }

        private void UpdateSurgeSnapshotAndVisuals(SurgeState nextState, float remainingSeconds)
        {
            surgeState = nextState;
            surgeRemainingTime = Mathf.Max(0f, remainingSeconds);
            float maxOverload = surgeController != null && surgeController.Config != null
                ? Mathf.Max(0.1f, surgeController.Config.OverloadDuration)
                : SurgeConfigSO.DefaultOverloadDuration;
            float maxCooldown = surgeController != null
                ? Mathf.Max(0.1f, surgeController.EffectiveCooldownDuration)
                : SurgeConfigSO.DefaultBaseCooldownDuration;

            int bucket;
            switch (surgeState)
            {
                case SurgeState.Active:
                    surgeCooldownRatio = HudRatioCalculator.ComputeSurgeCooldownRatio(surgeRemainingTime, maxOverload);
                    bucket = Mathf.FloorToInt(surgeRemainingTime * 20f);
                    if (lastFormattedSurgeState != SurgeState.Active || lastSurgeDisplayBucket != bucket)
                    {
                        surgeCountdownText = GameLocalization.SurgeActive(HudRatioCalculator.FormatSurgeCountdown(surgeRemainingTime, true));
                        lastFormattedSurgeState = SurgeState.Active;
                        lastSurgeDisplayBucket = bucket;
                    }
                    break;
                case SurgeState.Cooldown:
                    surgeCooldownRatio = HudRatioCalculator.ComputeSurgeCooldownRatio(surgeRemainingTime, maxCooldown);
                    bucket = surgeRemainingTime <= 0f ? 0 : Mathf.Clamp(Mathf.CeilToInt(surgeRemainingTime), 0, 99);
                    if (lastFormattedSurgeState != SurgeState.Cooldown || lastSurgeDisplayBucket != bucket)
                    {
                        surgeCountdownText = GameLocalization.SurgeCooldown(HudRatioCalculator.FormatSurgeCountdown(surgeRemainingTime, false));
                        lastFormattedSurgeState = SurgeState.Cooldown;
                        lastSurgeDisplayBucket = bucket;
                    }
                    break;
                case SurgeState.Locked:
                    surgeCooldownRatio = 0f;
                    if (lastFormattedSurgeState != SurgeState.Locked)
                    {
                        surgeCountdownText = GameLocalization.SurgeLocked;
                        lastFormattedSurgeState = SurgeState.Locked;
                        lastSurgeDisplayBucket = -1;
                    }
                    break;
                default:
                    surgeCooldownRatio = 0f;
                    if (lastFormattedSurgeState != SurgeState.Ready || string.IsNullOrEmpty(surgeCountdownText))
                    {
                        surgeCountdownText = GameLocalization.SurgeReady;
                        lastFormattedSurgeState = SurgeState.Ready;
                        lastSurgeDisplayBucket = -1;
                    }
                    break;
            }

            ApplySurgeVisuals();
        }

        private void HandleWaveClockUpdated(WaveClockUpdatedEvent evt)
        {
            elapsedWaveSeconds = Mathf.Max(0f, evt.ElapsedSeconds);
            targetWaveSeconds = evt.TargetSeconds > 0f
                ? evt.TargetSeconds
                : HudRatioCalculator.DefaultRunTargetDurationSeconds;
            formattedWaveClock = HudRatioCalculator.FormatSurvivalClock(elapsedWaveSeconds, targetWaveSeconds);
            ApplyClockVisuals();
        }

        private void HandleBossSpawned(BossSpawnedEvent evt)
        {
            isBossBarVisible = true;
            bossPhase = 1;
            bossCurrentHp = Mathf.Max(0f, evt.CurrentHp);
            bossMaxHp = Mathf.Max(1f, evt.MaxHp);
            bossHpRatio = HudRatioCalculator.ComputeNormalizedRatio(bossCurrentHp, bossMaxHp);
            ApplyBossVisuals();
        }

        private void HandleBossPhaseChanged(BossPhaseChangedEvent evt)
        {
            bossPhase = evt.Phase >= 2 ? 2 : 1;
            if (evt.MaxHp > 0f && evt.CurrentHp > 0f)
            {
                bossCurrentHp = Mathf.Max(0f, evt.CurrentHp);
                bossMaxHp = Mathf.Max(1f, evt.MaxHp);
                bossHpRatio = HudRatioCalculator.ComputeNormalizedRatio(bossCurrentHp, bossMaxHp);
            }

            ApplyBossVisuals();
        }

        private void HandleBossDialogue(BossDialogueEvent evt)
        {
            if (string.IsNullOrEmpty(evt.Line))
            {
                isBossDialogueVisible = false;
                bossDialogueRemainingSeconds = 0f;
                ApplyBossDialogueVisuals();
                return;
            }

            bossDialogueSpeaker = string.IsNullOrEmpty(evt.Speaker) ? GameLocalization.BossName : evt.Speaker;
            bossDialogueText = evt.Line;
            bossDialogueRemainingSeconds = evt.DurationSeconds > 0f ? evt.DurationSeconds : 4.5f;
            isBossDialogueEnraged = evt.IsPhase2Enraged;
            isBossDialogueVisible = true;
            ApplyBossDialogueVisuals();
        }

        private void HandleBossHpChanged(BossHpChangedEvent evt)
        {
            bossCurrentHp = Mathf.Max(0f, evt.CurrentHp);
            bossMaxHp = Mathf.Max(1f, evt.MaxHp);
            bossHpRatio = HudRatioCalculator.ComputeNormalizedRatio(bossCurrentHp, bossMaxHp);
            if (bossCurrentHp <= 0f)
            {
                bossHpRatio = 0f;
            }

            ApplyBossVisuals();
        }

        private void HandleEnemyKilled(EnemyKilledEvent evt)
        {
            killCount++;
            ApplyKillVisuals();
        }

        private void HandleLoadoutChanged()
        {
            RefreshLoadoutState();
            ApplyLoadoutVisuals();
        }

        private void HandleRunResetEvent()
        {
            RefreshFromCurrentState();
        }

        private void HandleLanguageChanged(GameLanguage _)
        {
            lastFormattedSurgeState = (SurgeState)(-1);
            lastSurgeDisplayBucket = -1;
            UpdateSurgeSnapshotAndVisuals(surgeState, surgeRemainingTime);
            RefreshLoadoutState();
            ApplyAllVisualStates();
        }

        private void RefreshFromCurrentState()
        {
            if (healthDamageService != null)
            {
                currentHp = Mathf.Max(0, healthDamageService.CurrentHp);
                maxHp = Mathf.Max(0, healthDamageService.MaxHp);
                hpRatio = HudRatioCalculator.ComputeHpFillRatio(currentHp, maxHp);
                isLowHp = HudRatioCalculator.IsAtOrBelowSurgeThreshold(currentHp, maxHp);
                isShielded = healthDamageService.ActiveShield > 0 || healthDamageService.SurgeShieldTimer > 0f;
            }
            else
            {
                hpRatio = HudRatioCalculator.ComputeHpFillRatio(currentHp, maxHp);
                isLowHp = HudRatioCalculator.IsAtOrBelowSurgeThreshold(currentHp, maxHp);
            }

            if (xpDraftService != null)
            {
                currentXp = xpDraftService.CurrentXp;
                xpToNextLevel = xpDraftService.XpToNextLevel;
                currentLevel = xpDraftService.CurrentLevel;
            }

            xpRatio = HudRatioCalculator.ComputeXpFillRatio(currentXp, xpToNextLevel);

            if (surgeController != null)
            {
                surgeState = surgeController.CurrentState;
                lastObservedControllerState = surgeState;
                if (surgeState == SurgeState.Active)
                {
                    UpdateSurgeSnapshotAndVisuals(SurgeState.Active, surgeController.OverloadRemainingTimer);
                }
                else if (surgeState == SurgeState.Cooldown)
                {
                    UpdateSurgeSnapshotAndVisuals(SurgeState.Cooldown, surgeController.CooldownRemainingTimer);
                }
                else
                {
                    UpdateSurgeSnapshotAndVisuals(surgeState, 0f);
                }
            }

            RefreshLoadoutState();
            ApplyAllVisualStates();
        }

        private void RefreshLoadoutState()
        {
            for (int i = 0; i < MaxLoadoutSlots; i++)
            {
                weaponSlotStates[i] = default;
                passiveSlotStates[i] = default;
            }

            if (autoWeaponManager == null)
            {
                return;
            }

            int wIndex = 0;
            IReadOnlyList<WeaponConfigSO> weapons = autoWeaponManager.WeaponCatalog;
            if (weapons != null)
            {
                for (int i = 0; i < weapons.Count && wIndex < MaxLoadoutSlots; i++)
                {
                    WeaponConfigSO cfg = weapons[i];
                    if (cfg == null)
                    {
                        continue;
                    }

                    int lv = autoWeaponManager.GetWeaponLevel(cfg.WeaponId);
                    if (lv > 0)
                    {
                        weaponSlotStates[wIndex++] = new HudLoadoutSlotState(
                            true,
                            GameLocalization.GetItemShortSlotCode(cfg.WeaponId, cfg.DisplayName, lv),
                            lv);
                    }
                }
            }

            int pIndex = 0;
            IReadOnlyList<PassiveConfigSO> passives = autoWeaponManager.PassiveCatalog;
            if (passives != null)
            {
                for (int i = 0; i < passives.Count && pIndex < MaxLoadoutSlots; i++)
                {
                    PassiveConfigSO cfg = passives[i];
                    if (cfg == null)
                    {
                        continue;
                    }

                    int lv = autoWeaponManager.GetPassiveLevel(cfg.PassiveId);
                    if (lv > 0)
                    {
                        passiveSlotStates[pIndex++] = new HudLoadoutSlotState(
                            true,
                            GameLocalization.GetItemShortSlotCode(cfg.PassiveId, cfg.DisplayName, lv),
                            lv);
                    }
                }
            }
        }

        private void ApplyAllVisualStates()
        {
            ApplyHpVisuals();
            ApplyXpVisuals();
            ApplySurgeVisuals();
            ApplyClockVisuals();
            ApplyBossVisuals();
            ApplyBossDialogueVisuals();
            ApplyKillVisuals();
            ApplyLoadoutVisuals();
            if (pauseButton != null)
            {
                pauseButton.text = GameLocalization.HudPauseButton;
            }
        }

        private void ApplyHpVisuals()
        {
            if (hpBarFill != null)
            {
                hpBarFill.style.width = new Length(hpRatio * 100f, LengthUnit.Percent);
            }

            if (hpLabel != null)
            {
                hpLabel.text = $"{currentHp}/{maxHp}";
            }

            if (hpShieldFrame != null)
            {
                hpShieldFrame.EnableInClassList("hp-shield--active", isShielded);
            }

            if (lowHpVignette != null)
            {
                bool showVignette = isLowHp || surgeState == SurgeState.Active;
                lowHpVignette.style.display = showVignette ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        private void ApplyXpVisuals()
        {
            if (xpBarFill != null)
            {
                xpBarFill.style.width = new Length(xpRatio * 100f, LengthUnit.Percent);
            }

            if (xpLevelLabel != null)
            {
                xpLevelLabel.text = GameLocalization.HudLevel(currentLevel);
            }
        }

        private void ApplySurgeVisuals()
        {
            if (surgeBadgeLabel != null)
            {
                surgeBadgeLabel.text = surgeCountdownText;
            }

            if (surgeCooldownFill != null)
            {
                surgeCooldownFill.style.width = new Length(surgeCooldownRatio * 100f, LengthUnit.Percent);
            }

            if (surgeBadge != null)
            {
                surgeBadge.EnableInClassList("surge--ready", surgeState == SurgeState.Ready);
                surgeBadge.EnableInClassList("surge--active", surgeState == SurgeState.Active);
                surgeBadge.EnableInClassList("surge--cooldown", surgeState == SurgeState.Cooldown);
                surgeBadge.EnableInClassList("surge--locked", surgeState == SurgeState.Locked);
            }
        }

        private void ApplyClockVisuals()
        {
            if (waveTimerLabel != null)
            {
                waveTimerLabel.text = formattedWaveClock;
            }
        }

        private void ApplyBossVisuals()
        {
            if (bossHpBar != null)
            {
                bossHpBar.style.display = isBossBarVisible ? DisplayStyle.Flex : DisplayStyle.None;
                bossHpBar.EnableInClassList("boss-hp-bar--phase2", bossPhase >= 2);
            }

            if (bossHpFill != null)
            {
                bossHpFill.style.width = new Length(bossHpRatio * 100f, LengthUnit.Percent);
                bossHpFill.EnableInClassList("boss-hp-fill--phase2", bossPhase >= 2);
            }

            if (bossHpLabel != null)
            {
                bossHpLabel.text = GameLocalization.BossHpBarText(
                    bossPhase,
                    Mathf.CeilToInt(bossCurrentHp),
                    Mathf.CeilToInt(bossMaxHp));
            }
        }

        private void ApplyBossDialogueVisuals()
        {
            if (bossDialogueBanner != null)
            {
                bossDialogueBanner.style.display = isBossDialogueVisible ? DisplayStyle.Flex : DisplayStyle.None;
                bossDialogueBanner.EnableInClassList("boss-dialogue--enraged", isBossDialogueEnraged);
            }

            if (bossDialogueIcon != null)
            {
                bossDialogueIcon.EnableInClassList("boss-dialogue-icon--enraged", isBossDialogueEnraged);
            }

            if (bossDialogueSpeakerLabel != null)
            {
                bossDialogueSpeakerLabel.text = bossDialogueSpeaker;
                bossDialogueSpeakerLabel.EnableInClassList("boss-dialogue-speaker--enraged", isBossDialogueEnraged);
            }

            if (bossDialogueTextLabel != null)
            {
                bossDialogueTextLabel.text = bossDialogueText;
            }
        }

        private void ApplyKillVisuals()
        {
            if (killCounterLabel != null)
            {
                killCounterLabel.text = GameLocalization.HudKills(killCount);
            }
        }

        private void ApplyLoadoutVisuals()
        {
            for (int i = 0; i < MaxLoadoutSlots; i++)
            {
                ApplySlotVisual(weaponSlotBoxes[i], weaponSlotLabels[i], weaponSlotPips, i, weaponSlotStates[i]);
                ApplySlotVisual(passiveSlotBoxes[i], passiveSlotLabels[i], passiveSlotPips, i, passiveSlotStates[i]);
            }
        }

        private static void ApplySlotVisual(
            VisualElement box,
            Label label,
            VisualElement[,] slotPips,
            int slotIndex,
            HudLoadoutSlotState state)
        {
            if (box != null)
            {
                box.EnableInClassList("loadout-slot--occupied", state.IsOccupied);
                box.EnableInClassList("loadout-slot--maxed", state.Level >= AutoWeaponManager.MaxUpgradeLevel);
            }

            if (label != null)
            {
                label.text = state.IsOccupied ? state.DisplayCode : string.Empty;
            }

            for (int p = 0; p < MaxSlotPips; p++)
            {
                VisualElement pip = slotPips[slotIndex, p];
                if (pip != null)
                {
                    pip.EnableInClassList("slot-pip--active", state.IsOccupied && p < state.Level);
                }
            }
        }

        private static void SetChildrenPickingIgnore(VisualElement container)
        {
            var children = container.Children();
            foreach (VisualElement child in children)
            {
                if (child is Button)
                {
                    continue;
                }

                child.pickingMode = PickingMode.Ignore;
                SetChildrenPickingIgnore(child);
            }
        }

        private void RebindPauseButton()
        {
            if (pauseButton != null)
            {
                pauseButton.clicked -= HandlePauseButtonClicked;
                pauseButton.clicked += HandlePauseButtonClicked;
            }
        }

        private void UnbindPauseButton()
        {
            if (pauseButton != null)
            {
                pauseButton.clicked -= HandlePauseButtonClicked;
            }
        }

        private void ResolveDependencies()
        {
            if (runStateManager == null) runStateManager = FindAnyObjectByType<RunStateManager>();
            if (runLifecycleController == null) runLifecycleController = FindAnyObjectByType<RunLifecycleController>();
            if (autoWeaponManager == null) autoWeaponManager = FindAnyObjectByType<AutoWeaponManager>();
            if (xpDraftService == null) xpDraftService = FindAnyObjectByType<XpDraftService>();
            if (healthDamageService == null) healthDamageService = FindAnyObjectByType<HealthDamageService>();
            if (surgeController == null) surgeController = FindAnyObjectByType<LastBreathSurgeController>();

            if (runLifecycleController != null && registeredLifecycle != runLifecycleController)
            {
                registeredLifecycle?.UnregisterResettable(this);
                runLifecycleController.RegisterResettable(this);
                registeredLifecycle = runLifecycleController;
            }
        }

        private void Subscribe()
        {
            if (!busSubscribed)
            {
                GameEventBus.OnHpChanged += HandleHpChanged;
                GameEventBus.OnShieldChanged += HandleShieldChanged;
                GameEventBus.OnXpChanged += HandleXpChanged;
                GameEventBus.OnSurgeStateChanged += HandleSurgeStateChanged;
                GameEventBus.OnWaveClockUpdated += HandleWaveClockUpdated;
                GameEventBus.OnBossSpawned += HandleBossSpawned;
                GameEventBus.OnBossPhaseChanged += HandleBossPhaseChanged;
                GameEventBus.OnBossHpChanged += HandleBossHpChanged;
                GameEventBus.OnBossDialogue += HandleBossDialogue;
                GameEventBus.OnEnemyKilled += HandleEnemyKilled;
                GameEventBus.OnLoadoutChanged += HandleLoadoutChanged;
                GameEventBus.OnRunReset += HandleRunResetEvent;
                busSubscribed = true;
            }

            if (autoWeaponManager != null && subscribedWeaponManager != autoWeaponManager)
            {
                if (subscribedWeaponManager != null)
                {
                    subscribedWeaponManager.OnLoadoutChanged -= HandleLoadoutChanged;
                }

                autoWeaponManager.OnLoadoutChanged += HandleLoadoutChanged;
                subscribedWeaponManager = autoWeaponManager;
            }

            if (!languageSubscribed)
            {
                GameLocalization.OnLanguageChanged += HandleLanguageChanged;
                languageSubscribed = true;
            }
        }

        private void Unsubscribe()
        {
            if (busSubscribed)
            {
                GameEventBus.OnHpChanged -= HandleHpChanged;
                GameEventBus.OnShieldChanged -= HandleShieldChanged;
                GameEventBus.OnXpChanged -= HandleXpChanged;
                GameEventBus.OnSurgeStateChanged -= HandleSurgeStateChanged;
                GameEventBus.OnWaveClockUpdated -= HandleWaveClockUpdated;
                GameEventBus.OnBossSpawned -= HandleBossSpawned;
                GameEventBus.OnBossPhaseChanged -= HandleBossPhaseChanged;
                GameEventBus.OnBossHpChanged -= HandleBossHpChanged;
                GameEventBus.OnBossDialogue -= HandleBossDialogue;
                GameEventBus.OnEnemyKilled -= HandleEnemyKilled;
                GameEventBus.OnLoadoutChanged -= HandleLoadoutChanged;
                GameEventBus.OnRunReset -= HandleRunResetEvent;
                busSubscribed = false;
            }

            if (subscribedWeaponManager != null)
            {
                subscribedWeaponManager.OnLoadoutChanged -= HandleLoadoutChanged;
                subscribedWeaponManager = null;
            }

            if (languageSubscribed)
            {
                GameLocalization.OnLanguageChanged -= HandleLanguageChanged;
                languageSubscribed = false;
            }
        }
    }
}
