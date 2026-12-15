using System;
using LastSpark.Core.Lifecycle;
using LastSpark.Foundation.Events;
using LastSpark.Foundation.Input;
using LastSpark.Foundation.Movement;
using UnityEngine;

namespace LastSpark.Core.State
{
    /// <summary>
    /// High-level simulation phases managed exclusively by <see cref="RunStateManager"/>.
    /// </summary>
    public enum RunPhase
    {
        /// <summary>Title screen state prior to starting a run.</summary>
        Title = 0,

        /// <summary>Active gameplay simulation state (<c>Time.timeScale == 1f</c>, movement unlocked).</summary>
        Playing = 1,

        /// <summary>Level-up Draft modal pause state (<c>Time.timeScale == 0f</c>, movement locked).</summary>
        Drafting = 2,

        /// <summary>Manual pause menu state (<c>Time.timeScale == 0f</c>, movement locked).</summary>
        Paused = 3,

        /// <summary>End-run victory screen state (<c>Time.timeScale == 0f</c>, movement locked).</summary>
        Victory = 4,

        /// <summary>End-run defeat screen state (<c>Time.timeScale == 0f</c>, movement locked).</summary>
        Defeat = 5
    }

    /// <summary>
    /// Single-authority owner of <see cref="RunPhase"/>, <see cref="Time.timeScale"/> (<c>0f</c>/<c>1f</c>),
    /// and <see cref="PlayerMovement.LockMovement(bool)"/> transitions per ADR-0003.
    /// Enforces strict modal precedence <c>EndRun &gt; Draft &gt; Pause &gt; Playing</c>.
    /// </summary>
    /// <remarks>
    /// All state is per-instance (zero mutable static fields) for Unity 6.6 skipped Domain Reload
    /// compatibility, and <see cref="OnDestroy"/> restores <see cref="Time.timeScale"/> to <c>1f</c> cleanly.
    /// </remarks>
    /// <example>
    /// <code>
    /// var stateManager = host.AddComponent&lt;RunStateManager&gt;();
    /// stateManager.Configure(playerMovement, inputReader);
    /// stateManager.StartPlaying();
    /// stateManager.RequestDraftPause();   // Time.timeScale = 0f, LockMovement(true)
    /// stateManager.NotifyDraftFinished(); // Time.timeScale = 1f, LockMovement(false)
    /// </code>
    /// </example>
    public sealed class RunStateManager : MonoBehaviour, IRunLifecycleResettable
    {
        /// <summary>Default unscaled input lock duration when opening a Draft card selection (<c>0.2s</c>).</summary>
        public const float DefaultDraftInputGuardSeconds = 0.2f;

        /// <summary>Maximum unscaled delta time accumulated per frame on the Draft input guard (<c>0.05s</c>).</summary>
        public const float MaxUnscaledGuardStep = 0.05f;

        [Header("Dependencies")]
        [SerializeField]
        private PlayerMovement playerMovement;

        [SerializeField]
        private PlayerInputReader inputReader;

        [Header("Startup")]
        [SerializeField]
        private RunPhase initialPhase = RunPhase.Title;

        private PlayerInputReader subscribedInputReader;
        private float draftInputGuardRemaining;

        /// <summary>Raised whenever <see cref="CurrentPhase"/> changes.</summary>
        public event Action<RunPhase> OnPhaseChanged;

        /// <summary>Current active <see cref="RunPhase"/>.</summary>
        public RunPhase CurrentPhase { get; private set; } = RunPhase.Title;

        /// <summary>
        /// <c>true</c> only when <see cref="CurrentPhase"/> is <see cref="RunPhase.Playing"/> and
        /// <see cref="Time.timeScale"/> is greater than <c>0f</c>.
        /// </summary>
        public bool IsPlaying => CurrentPhase == RunPhase.Playing && Time.timeScale > 0f;

        /// <summary>Wired <see cref="PlayerMovement"/> controlled by movement locks.</summary>
        public PlayerMovement PlayerMovement => playerMovement;

        /// <summary>Wired <see cref="PlayerInputReader"/> supplying <c>UI/Pause</c> events.</summary>
        public PlayerInputReader InputReader => inputReader;

        /// <summary>Remaining unscaled Draft click-guard duration in seconds (<c>[0, 0.2]</c>).</summary>
        public float DraftInputGuardRemaining => draftInputGuardRemaining;

        /// <summary><c>true</c> only while in <see cref="RunPhase.Drafting"/> and past the <c>0.2s</c> unscaled guard.</summary>
        public bool IsDraftInputUnlocked => CurrentPhase == RunPhase.Drafting && draftInputGuardRemaining <= 0f;

        private void Awake()
        {
            SubscribeInputReader(inputReader);

            if (initialPhase == RunPhase.Playing)
            {
                StartPlaying();
            }
            else
            {
                TransitionTo(initialPhase, lockMovement: true, timeScale: 0f);
            }
        }

        private void OnEnable()
        {
            SubscribeToPlayerDeath();
        }

        private void OnDisable()
        {
            UnsubscribeFromPlayerDeath();
        }

        private void Update()
        {
            if (CurrentPhase == RunPhase.Drafting && draftInputGuardRemaining > 0f)
            {
                TickDraftInputGuard(Time.unscaledDeltaTime);
            }
        }

        private void OnDestroy()
        {
            UnsubscribeFromPlayerDeath();
            RestoreTimeScaleOnShutdown();
            OnPhaseChanged = null;
        }

        /// <summary>
        /// Wires <see cref="PlayerMovement"/> and optional <see cref="PlayerInputReader"/> dependencies
        /// for runtime bootstrapping or tests, subscribing cleanly to <see cref="PlayerInputReader.OnPausePressed"/>.
        /// </summary>
        /// <param name="movement">Player movement component whose lock state is driven.</param>
        /// <param name="reader">Optional input reader raising <c>OnPausePressed</c>.</param>
        public void Configure(PlayerMovement movement, PlayerInputReader reader = null)
        {
            playerMovement = movement;
            inputReader = reader;
            SubscribeInputReader(reader);
            if (isActiveAndEnabled)
            {
                SubscribeToPlayerDeath();
            }
        }

        /// <summary>
        /// Resets the <c>0.2s</c> unscaled Draft input guard (used when advancing sequentially to a queued Draft card).
        /// </summary>
        public void ResetDraftInputGuard()
        {
            if (CurrentPhase == RunPhase.Drafting)
            {
                draftInputGuardRemaining = DefaultDraftInputGuardSeconds;
            }
        }

        /// <summary>
        /// Advances the unscaled Draft input guard timer using <c>Mathf.Min(rawUnscaledDeltaTime, 0.05f)</c>
        /// so frame stalls never bypass the <c>0.2s</c> click guard in a single step.
        /// </summary>
        /// <param name="rawUnscaledDeltaTime">Raw frame unscaled delta time in seconds.</param>
        public void TickDraftInputGuard(float rawUnscaledDeltaTime)
        {
            if (CurrentPhase != RunPhase.Drafting || draftInputGuardRemaining <= 0f)
            {
                return;
            }

            if (float.IsNaN(rawUnscaledDeltaTime) || float.IsInfinity(rawUnscaledDeltaTime) || rawUnscaledDeltaTime <= 0f)
            {
                return;
            }

            float step = Mathf.Min(rawUnscaledDeltaTime, MaxUnscaledGuardStep);
            draftInputGuardRemaining = Mathf.Max(0f, draftInputGuardRemaining - step);
            if (draftInputGuardRemaining <= 0.0001f)
            {
                draftInputGuardRemaining = 0f;
            }
        }

        /// <summary>
        /// Transitions to <see cref="RunPhase.Title"/>, locks player movement, and sets <see cref="Time.timeScale"/> to <c>0f</c>.
        /// </summary>
        public void EnterTitle()
        {
            TransitionTo(RunPhase.Title, lockMovement: true, timeScale: 0f);
        }

        /// <summary>
        /// Transitions to <see cref="RunPhase.Playing"/>, restores <see cref="Time.timeScale"/> to <c>1f</c>,
        /// and unlocks player movement with immediate input re-poll.
        /// </summary>
        public void StartPlaying()
        {
            TransitionTo(RunPhase.Playing, lockMovement: false, timeScale: 1f);
        }

        /// <summary>
        /// Enters <see cref="RunPhase.Drafting"/>, locking movement and setting <see cref="Time.timeScale"/> to <c>0f</c>.
        /// Ignored during <see cref="RunPhase.Victory"/> and <see cref="RunPhase.Defeat"/> per
        /// <c>EndRun &gt; Draft &gt; Pause &gt; Playing</c> precedence.
        /// </summary>
        public void RequestDraftPause()
        {
            if (CurrentPhase == RunPhase.Title ||
                CurrentPhase == RunPhase.Victory ||
                CurrentPhase == RunPhase.Defeat)
            {
                return;
            }

            TransitionTo(RunPhase.Drafting, lockMovement: true, timeScale: 0f);
        }

        /// <summary>
        /// Completes an active Draft pause and resumes <see cref="RunPhase.Playing"/>.
        /// Ignored unless <see cref="CurrentPhase"/> is currently <see cref="RunPhase.Drafting"/> so
        /// preempting Victory/Defeat states are never overwritten.
        /// </summary>
        public void NotifyDraftFinished()
        {
            if (CurrentPhase != RunPhase.Drafting)
            {
                return;
            }

            TransitionTo(RunPhase.Playing, lockMovement: false, timeScale: 1f);
        }

        /// <summary>
        /// Toggles between <see cref="RunPhase.Playing"/> and <see cref="RunPhase.Paused"/>.
        /// Ignored during <see cref="RunPhase.Title"/>, <see cref="RunPhase.Drafting"/>,
        /// <see cref="RunPhase.Victory"/>, and <see cref="RunPhase.Defeat"/>.
        /// </summary>
        public void TogglePause()
        {
            if (CurrentPhase == RunPhase.Title ||
                CurrentPhase == RunPhase.Drafting ||
                CurrentPhase == RunPhase.Victory ||
                CurrentPhase == RunPhase.Defeat)
            {
                return;
            }

            if (CurrentPhase == RunPhase.Playing)
            {
                TransitionTo(RunPhase.Paused, lockMovement: true, timeScale: 0f);
            }
            else if (CurrentPhase == RunPhase.Paused)
            {
                TransitionTo(RunPhase.Playing, lockMovement: false, timeScale: 1f);
            }
        }

        /// <summary>
        /// Transitions immediately to <see cref="RunPhase.Victory"/> (preempting <c>Drafting</c> or
        /// <c>Paused</c>), locks movement, and sets <see cref="Time.timeScale"/> to <c>0f</c>.
        /// Ignored if already <see cref="RunPhase.Defeat"/>.
        /// </summary>
        public void TriggerVictory()
        {
            if (CurrentPhase == RunPhase.Defeat)
            {
                return;
            }

            TransitionTo(RunPhase.Victory, lockMovement: true, timeScale: 0f);
        }

        /// <summary>
        /// Transitions immediately to <see cref="RunPhase.Defeat"/> (preempting <c>Drafting</c> or
        /// <c>Paused</c>), locks movement, and sets <see cref="Time.timeScale"/> to <c>0f</c>.
        /// Ignored if in <see cref="RunPhase.Victory"/> or <see cref="RunPhase.Title"/>.
        /// </summary>
        public void TriggerDefeat()
        {
            if (CurrentPhase == RunPhase.Victory || CurrentPhase == RunPhase.Title)
            {
                return;
            }

            TransitionTo(RunPhase.Defeat, lockMovement: true, timeScale: 0f);
        }

        /// <summary>
        /// Restores active gameplay state (<see cref="RunPhase.Playing"/>, <c>Time.timeScale = 1f</c>,
        /// unlocked movement, and zeroed Draft input guard) when <see cref="RunLifecycleController.ResetRun"/> executes.
        /// </summary>
        public void OnRunReset()
        {
            StartPlaying();
        }

        /// <summary>
        /// Unsubscribes input callbacks and restores <see cref="Time.timeScale"/> to <c>1f</c> during
        /// teardown or test cleanup.
        /// </summary>
        public void RestoreTimeScaleOnShutdown()
        {
            UnsubscribeInputReader();
            Time.timeScale = 1f;
        }

        private void TransitionTo(RunPhase nextPhase, bool lockMovement, float timeScale)
        {
            bool phaseChanged = CurrentPhase != nextPhase;
            CurrentPhase = nextPhase;
            Time.timeScale = timeScale;
            draftInputGuardRemaining = nextPhase == RunPhase.Drafting ? DefaultDraftInputGuardSeconds : 0f;

            if (playerMovement != null)
            {
                playerMovement.LockMovement(lockMovement);
            }

            if (phaseChanged)
            {
                OnPhaseChanged?.Invoke(nextPhase);
            }
        }

        private void SubscribeToPlayerDeath()
        {
            GameEventBus.OnPlayerDied -= HandlePlayerDied;
            GameEventBus.OnPlayerDied += HandlePlayerDied;
        }

        private void UnsubscribeFromPlayerDeath()
        {
            GameEventBus.OnPlayerDied -= HandlePlayerDied;
        }

        private void HandlePlayerDied()
        {
            TriggerDefeat();
        }

        private void SubscribeInputReader(PlayerInputReader reader)
        {
            if (ReferenceEquals(subscribedInputReader, reader))
            {
                return;
            }

            UnsubscribeInputReader();

            if (reader != null)
            {
                reader.OnPausePressed += HandlePausePressed;
                subscribedInputReader = reader;
            }
        }

        private void UnsubscribeInputReader()
        {
            if (subscribedInputReader != null)
            {
                subscribedInputReader.OnPausePressed -= HandlePausePressed;
                subscribedInputReader = null;
            }
        }

        private void HandlePausePressed()
        {
            TogglePause();
        }
    }
}
