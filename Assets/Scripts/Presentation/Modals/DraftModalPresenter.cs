using System;
using System.Collections.Generic;
using LastSpark.Core.Lifecycle;
using LastSpark.Core.Progression;
using LastSpark.Core.State;
using LastSpark.Foundation.Input;
using LastSpark.Foundation.Localization;
using LastSpark.Presentation.Audio;
using UnityEngine;
using UnityEngine.UIElements;

namespace LastSpark.Presentation.Modals
{
    /// <summary>
    /// Event-driven presenter for <c>Draft_Modal</c> (<c>Story 8-2</c>, <c>P-01</c>, <c>TR-ui-002</c>):
    /// binds <c>UI/Draft1..3</c> + card click events, enforces <see cref="RunStateManager.IsDraftInputUnlocked"/>
    /// (<c>0.2s</c> unscaled guard), hides card slot <c>#3</c> + disables hotkey <c>3</c> on 2-card Fallbacks,
    /// and clears cleanly if aborted by player death.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DraftModalPresenter : MonoBehaviour, IRunLifecycleResettable
    {
        public const int MaxCardSlots = XpDraftService.DraftCardChoiceCount;

        [Header("Optional Dependencies")]
        [SerializeField]
        private UIDocument uiDocument;

        [SerializeField]
        private XpDraftService xpDraftService;

        [SerializeField]
        private RunStateManager runStateManager;

        [SerializeField]
        private PlayerInputReader inputReader;

        [SerializeField]
        private RunLifecycleController runLifecycleController;

        private readonly List<DraftCardDefinition> presentedCards = new List<DraftCardDefinition>(MaxCardSlots);
        private readonly Button[] cardButtons = new Button[MaxCardSlots];
        private readonly Label[] cardBadgeLabels = new Label[MaxCardSlots];
        private readonly Label[] cardFocusArrowLabels = new Label[MaxCardSlots];
        private readonly Label[] cardTitleLabels = new Label[MaxCardSlots];
        private readonly Label[] cardDescLabels = new Label[MaxCardSlots];
        private readonly Label[] cardKeyLabels = new Label[MaxCardSlots];
        private readonly Action[] slotClickHandlers = new Action[MaxCardSlots];
        private readonly EventCallback<PointerEnterEvent>[] slotPointerEnterHandlers = new EventCallback<PointerEnterEvent>[MaxCardSlots];
        private readonly EventCallback<FocusInEvent>[] slotFocusInHandlers = new EventCallback<FocusInEvent>[MaxCardSlots];

        private Label draftLevelLabel;
        private Label draftFootnoteLabel;
        private IAudioService audioService;
        private bool languageSubscribed;

        private XpDraftService subscribedDraftService;
        private PlayerInputReader subscribedInputReader;
        private RunLifecycleController registeredLifecycle;

        private int presentedLevel = 1;
        private int focusedSlotIndex = 0;
        private bool isOpen;

        /// <summary>Whether Draft modal currently has active cards presented.</summary>
        public bool IsOpen => isOpen;

        /// <summary>Count of active draft cards currently displayed (<c>0..3</c>).</summary>
        public int VisibleCardCount => presentedCards.Count;

        /// <summary>Player level shown in the Draft modal header.</summary>
        public int PresentedLevel => presentedLevel;

        /// <summary>Currently keyboard/pointer focused card index (<c>0..2</c>).</summary>
        public int FocusedSlotIndex => focusedSlotIndex;

        /// <summary>Read-only list of currently presented cards.</summary>
        public IReadOnlyList<DraftCardDefinition> PresentedCards => presentedCards;

        private void Awake()
        {
            EnsureClickHandlersBuilt();
            ResolveDependencies();
            if (uiDocument != null && uiDocument.rootVisualElement != null)
            {
                BindRoot(uiDocument.rootVisualElement);
            }
        }

        private void OnEnable()
        {
            EnsureClickHandlersBuilt();
            ResolveDependencies();
            if (uiDocument != null && uiDocument.rootVisualElement != null)
            {
                BindRoot(uiDocument.rootVisualElement);
            }
            else
            {
                RebindCardButtons();
            }

            Subscribe();
            SyncFromDraftService();
        }

        private void OnDisable()
        {
            Unsubscribe();
            UnbindCardButtons();
        }

        private void OnDestroy()
        {
            Unsubscribe();
            UnbindCardButtons();
            if (registeredLifecycle != null)
            {
                registeredLifecycle.UnregisterResettable(this);
                registeredLifecycle = null;
            }
        }

        /// <summary>
        /// Programmatic dependency injection for PlayMode tests or bootstrappers.
        /// </summary>
        public void Configure(
            XpDraftService draftService,
            RunStateManager stateManager,
            PlayerInputReader reader = null,
            RunLifecycleController lifecycle = null,
            IAudioService targetAudioService = null,
            UIDocument document = null)
        {
            xpDraftService = draftService;
            runStateManager = stateManager;
            if (reader != null) inputReader = reader;
            if (lifecycle != null) runLifecycleController = lifecycle;
            if (targetAudioService != null) audioService = targetAudioService;
            if (document != null) uiDocument = document;

            EnsureClickHandlersBuilt();
            ResolveDependencies();
            if (uiDocument != null && uiDocument.rootVisualElement != null)
            {
                BindRoot(uiDocument.rootVisualElement);
            }

            if (isActiveAndEnabled)
            {
                Subscribe();
                SyncFromDraftService();
            }
        }

        /// <summary>
        /// Binds optional UI Toolkit elements by deterministic names (<c>#draft-card-0..2</c>, <c>#draft-level-label</c>).
        /// </summary>
        public void BindRoot(VisualElement root)
        {
            EnsureClickHandlersBuilt();
            UnbindCardButtons();
            if (root == null)
            {
                return;
            }

            draftLevelLabel = root.Q<Label>("draft-level-label");
            draftFootnoteLabel = root.Q<Label>("draft-footnote-label");
            for (int i = 0; i < MaxCardSlots; i++)
            {
                cardButtons[i] = root.Q<Button>($"draft-card-{i}");
                cardBadgeLabels[i] = root.Q<Label>($"draft-card-badge-{i}");
                cardFocusArrowLabels[i] = root.Q<Label>($"draft-card-arrow-{i}");
                cardTitleLabels[i] = root.Q<Label>($"draft-card-title-{i}");
                cardDescLabels[i] = root.Q<Label>($"draft-card-desc-{i}");
                cardKeyLabels[i] = root.Q<Label>($"draft-card-key-{i}");

                if (cardButtons[i] != null)
                {
                    cardButtons[i].clicked += slotClickHandlers[i];
                    cardButtons[i].RegisterCallback(slotPointerEnterHandlers[i]);
                    cardButtons[i].RegisterCallback(slotFocusInHandlers[i]);
                }
            }

            ApplyCardVisuals();
        }

        /// <summary>Returns whether card slot <paramref name="slotIndex"/> is visible (false for slot #3 in 2-card Fallbacks).</summary>
        public bool IsCardSlotVisible(int slotIndex)
        {
            if (!isOpen || slotIndex < 0 || slotIndex >= presentedCards.Count)
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Attempts to select card <paramref name="slotIndex"/> (<c>0..2</c>) via hotkey or pointer click.
        /// Returns <c>false</c> when locked by the <c>0.2s</c> unscaled guard or when slot index is hidden/invalid.
        /// </summary>
        public bool TrySelectSlot(int slotIndex)
        {
            if (!isOpen || xpDraftService == null)
            {
                return false;
            }

            if (slotIndex < 0 || slotIndex >= presentedCards.Count)
            {
                return false;
            }

            if (runStateManager != null &&
                (runStateManager.CurrentPhase != RunPhase.Drafting || !runStateManager.IsDraftInputUnlocked))
            {
                return false;
            }

            bool accepted = xpDraftService.TrySelectDraftCard(slotIndex);
            if (accepted)
            {
                audioService?.PlaySfx(SfxCueId.UiClick);
            }

            return accepted;
        }

        /// <summary>Updates keyboard/visual focus highlight (<c>#FFD166</c> double border + arrow cue).</summary>
        public void SetFocusedSlot(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= MaxCardSlots)
            {
                return;
            }

            focusedSlotIndex = slotIndex;
            ApplyFocusVisuals();
        }

        /// <inheritdoc />
        public void OnRunReset()
        {
            ClearPresentedCards();
        }

        private void HandleDraftPresented(IReadOnlyList<DraftCardDefinition> cards, int remainingQueueCount)
        {
            presentedCards.Clear();
            presentedLevel = xpDraftService != null
                ? Mathf.Max(1, xpDraftService.CurrentLevel)
                : Mathf.Max(1, remainingQueueCount);
            isOpen = true;
            focusedSlotIndex = 0;

            if (cards != null)
            {
                int count = Mathf.Min(cards.Count, MaxCardSlots);
                for (int i = 0; i < count; i++)
                {
                    presentedCards.Add(cards[i]);
                }
            }

            audioService?.PlaySfx(SfxCueId.DraftOpen);
            ApplyCardVisuals();
        }

        private void HandleDraftClosedOrAborted()
        {
            ClearPresentedCards();
        }

        private void HandleDraftHotkeyPressed(int slotIndex)
        {
            TrySelectSlot(slotIndex);
        }

        private void SyncFromDraftService()
        {
            if (xpDraftService != null && xpDraftService.IsDraftOpen && xpDraftService.ActiveDraftCards.Count > 0)
            {
                HandleDraftPresented(xpDraftService.ActiveDraftCards, xpDraftService.CurrentLevel);
            }
            else
            {
                ClearPresentedCards();
            }
        }

        private void ClearPresentedCards()
        {
            isOpen = false;
            presentedCards.Clear();
            ApplyCardVisuals();
        }

        private void ApplyCardVisuals()
        {
            if (draftLevelLabel != null)
            {
                draftLevelLabel.text = GameLocalization.DraftHeader(presentedLevel);
            }

            if (draftFootnoteLabel != null)
            {
                draftFootnoteLabel.text = GameLocalization.DraftFootnote;
            }

            for (int i = 0; i < MaxCardSlots; i++)
            {
                bool visible = IsCardSlotVisible(i);
                if (cardButtons[i] != null)
                {
                    cardButtons[i].style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
                }

                if (!visible)
                {
                    continue;
                }

                DraftCardDefinition card = presentedCards[i];
                if (cardBadgeLabels[i] != null)
                {
                    cardBadgeLabels[i].text = FormatCardBadge(card);
                }

                if (cardTitleLabels[i] != null)
                {
                    cardTitleLabels[i].text = GameLocalization.GetItemDisplayName(card.CardId, card.Title);
                }

                if (cardDescLabels[i] != null)
                {
                    cardDescLabels[i].text = GameLocalization.GetUpgradeDescription(card.CardId, card.NextLevel, card.Description);
                }

                if (cardKeyLabels[i] != null)
                {
                    cardKeyLabels[i].text = $"[{i + 1}]";
                }
            }

            ApplyFocusVisuals();
        }

        private void ApplyFocusVisuals()
        {
            for (int i = 0; i < MaxCardSlots; i++)
            {
                bool isFocused = i == focusedSlotIndex;
                if (cardButtons[i] != null)
                {
                    cardButtons[i].EnableInClassList("draft-card--focused", isFocused);
                }

                if (cardFocusArrowLabels[i] != null)
                {
                    cardFocusArrowLabels[i].style.display = isFocused ? DisplayStyle.Flex : DisplayStyle.None;
                }
            }
        }

        private static string FormatCardBadge(DraftCardDefinition card)
        {
            if (card.IsFallback)
            {
                return GameLocalization.DraftBadgeFallback;
            }

            if (!card.IsOwned || card.NextLevel <= 1)
            {
                return GameLocalization.DraftBadgeNew;
            }

            if (card.Category == UpgradeSlotCategory.Weapon && card.NextLevel >= card.MaxLevel)
            {
                return GameLocalization.DraftBadgeSynergy;
            }

            return GameLocalization.DraftBadgeLevel(card.NextLevel);
        }

        private void HandleLanguageChanged(GameLanguage _)
        {
            ApplyCardVisuals();
        }

        private void EnsureClickHandlersBuilt()
        {
            if (slotClickHandlers[0] != null)
            {
                return;
            }

            for (int i = 0; i < MaxCardSlots; i++)
            {
                int capturedIndex = i;
                slotClickHandlers[i] = () => TrySelectSlot(capturedIndex);
                slotPointerEnterHandlers[i] = _ => SetFocusedSlot(capturedIndex);
                slotFocusInHandlers[i] = _ => SetFocusedSlot(capturedIndex);
            }
        }

        private void ResolveDependencies()
        {
            if (xpDraftService == null) xpDraftService = FindAnyObjectByType<XpDraftService>();
            if (runStateManager == null) runStateManager = FindAnyObjectByType<RunStateManager>();
            if (inputReader == null) inputReader = FindAnyObjectByType<PlayerInputReader>();
            if (runLifecycleController == null) runLifecycleController = FindAnyObjectByType<RunLifecycleController>();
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
            if (xpDraftService != null && subscribedDraftService != xpDraftService)
            {
                if (subscribedDraftService != null)
                {
                    subscribedDraftService.OnDraftPresented -= HandleDraftPresented;
                    subscribedDraftService.OnDraftClosed -= HandleDraftClosedOrAborted;
                    subscribedDraftService.OnDraftAborted -= HandleDraftClosedOrAborted;
                }

                xpDraftService.OnDraftPresented += HandleDraftPresented;
                xpDraftService.OnDraftClosed += HandleDraftClosedOrAborted;
                xpDraftService.OnDraftAborted += HandleDraftClosedOrAborted;
                subscribedDraftService = xpDraftService;
            }

            if (inputReader != null && subscribedInputReader != inputReader)
            {
                if (subscribedInputReader != null)
                {
                    subscribedInputReader.OnDraftSlotPressed -= HandleDraftHotkeyPressed;
                }

                inputReader.OnDraftSlotPressed += HandleDraftHotkeyPressed;
                subscribedInputReader = inputReader;
            }

            if (!languageSubscribed)
            {
                GameLocalization.OnLanguageChanged += HandleLanguageChanged;
                languageSubscribed = true;
            }
        }

        private void Unsubscribe()
        {
            if (subscribedDraftService != null)
            {
                subscribedDraftService.OnDraftPresented -= HandleDraftPresented;
                subscribedDraftService.OnDraftClosed -= HandleDraftClosedOrAborted;
                subscribedDraftService.OnDraftAborted -= HandleDraftClosedOrAborted;
                subscribedDraftService = null;
            }

            if (subscribedInputReader != null)
            {
                subscribedInputReader.OnDraftSlotPressed -= HandleDraftHotkeyPressed;
                subscribedInputReader = null;
            }

            if (languageSubscribed)
            {
                GameLocalization.OnLanguageChanged -= HandleLanguageChanged;
                languageSubscribed = false;
            }
        }

        private void RebindCardButtons()
        {
            UnbindCardButtons();
            for (int i = 0; i < MaxCardSlots; i++)
            {
                if (cardButtons[i] != null && slotClickHandlers[i] != null)
                {
                    cardButtons[i].clicked += slotClickHandlers[i];
                    cardButtons[i].RegisterCallback(slotPointerEnterHandlers[i]);
                    cardButtons[i].RegisterCallback(slotFocusInHandlers[i]);
                }
            }
        }

        private void UnbindCardButtons()
        {
            for (int i = 0; i < MaxCardSlots; i++)
            {
                if (cardButtons[i] != null && slotClickHandlers[i] != null)
                {
                    cardButtons[i].clicked -= slotClickHandlers[i];
                    cardButtons[i].UnregisterCallback(slotPointerEnterHandlers[i]);
                    cardButtons[i].UnregisterCallback(slotFocusInHandlers[i]);
                }
            }
        }
    }
}
