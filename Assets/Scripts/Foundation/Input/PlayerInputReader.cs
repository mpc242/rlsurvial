using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace LastSpark.Foundation.Input
{
    /// <summary>
    /// Abstraction over player movement and pause input polling so gameplay and foundation
    /// components can inject deterministic test doubles without static singletons.
    /// </summary>
    /// <example>
    /// <code>
    /// Vector2 move = inputReader.ReadMoveInput();
    /// if (inputReader.IsFocused)
    /// {
    ///     playerMovement.ApplyMoveInput(move);
    /// }
    /// </code>
    /// </example>
    public interface IPlayerInputReader
    {
        /// <summary>Most recently polled and normalized 2D movement vector.</summary>
        Vector2 CurrentMoveInput { get; }

        /// <summary>Whether the application window currently holds input focus.</summary>
        bool IsFocused { get; }

        /// <summary>Raised when the <c>UI/Pause</c> action (<c>Escape</c> or <c>P</c>) is performed.</summary>
        event Action OnPausePressed;

        /// <summary>
        /// Polls and normalizes the current <c>Gameplay/Move</c> vector with zero heap allocations.
        /// </summary>
        /// <returns>Normalized 2D movement vector, or <see cref="Vector2.zero"/> when unfocused or within deadzone.</returns>
        Vector2 ReadMoveInput();
    }

    /// <summary>
    /// Reads player movement (<c>Gameplay/Move</c>) and pause (<c>UI/Pause</c>) inputs solely from the
    /// generated <see cref="InputSystem_Actions"/> C# wrapper (zero legacy <c>UnityEngine.Input</c> calls).
    /// Applies deadzone filtering and 8-direction normalization, keeps <c>Gameplay</c> enabled across
    /// Pause/Draft, and clears held movement immediately when <see cref="Application.focusChanged"/> reports
    /// focus loss.
    /// </summary>
    /// <remarks>
    /// All state is stored per-instance (no mutable static caches) so Unity 6.6 skipped Domain Reload
    /// Play Mode sessions remain clean.
    /// </remarks>
    /// <example>
    /// <code>
    /// var host = new GameObject("PlayerInput");
    /// var reader = host.AddComponent&lt;PlayerInputReader&gt;();
    /// reader.OnPausePressed += () => Debug.Log("Pause requested");
    /// Vector2 normalizedMove = reader.ReadMoveInput();
    /// </code>
    /// </example>
    public sealed class PlayerInputReader : MonoBehaviour, IPlayerInputReader
    {
        /// <summary>Default radial deadzone applied to <c>Gameplay/Move</c> input noise.</summary>
        public const float DefaultDeadzone = 0.15f;

        /// <summary>Name of the gameplay action map inside <see cref="InputSystem_Actions"/>.</summary>
        public const string GameplayMapName = "Gameplay";

        /// <summary>Name of the movement action inside the <c>Gameplay</c> map.</summary>
        public const string MoveActionName = "Move";

        /// <summary>Name of the UI action map inside <see cref="InputSystem_Actions"/>.</summary>
        public const string UiMapName = "UI";

        /// <summary>Name of the pause action inside the <c>UI</c> map.</summary>
        public const string PauseActionName = "Pause";

        [Header("Input Filtering")]
        [SerializeField, Range(0f, 0.9f)]
        private float inputDeadzone = DefaultDeadzone;

        private InputSystem_Actions inputActions;
        private Vector2 currentMoveInput;
        private bool isFocused = true;
        private bool isInitialized;
        private bool isFocusSubscribed;
        private bool isPauseSubscribed;
        private bool isDraftHotkeysSubscribed;

        /// <summary>Raised when the <c>UI/Pause</c> action (<c>Escape</c> or <c>P</c>) is performed.</summary>
        public event Action OnPausePressed;

        /// <summary>Raised when <c>UI/Draft1</c>, <c>Draft2</c>, or <c>Draft3</c> (<c>0..2</c>) is performed.</summary>
        public event Action<int> OnDraftSlotPressed;

        /// <inheritdoc />
        public Vector2 CurrentMoveInput => currentMoveInput;

        /// <inheritdoc />
        public bool IsFocused => isFocused;

        /// <summary>Configured radial deadzone threshold.</summary>
        public float InputDeadzone => inputDeadzone;

        /// <summary>Whether the underlying <see cref="InputSystem_Actions"/> wrapper is initialized.</summary>
        public bool IsInitialized => isInitialized && inputActions != null;

        /// <summary>Whether the <c>Gameplay</c> action map is currently enabled.</summary>
        public bool IsGameplayMapEnabled => inputActions != null && inputActions.Gameplay.enabled;

        /// <summary>Whether the <c>UI</c> action map is currently enabled.</summary>
        public bool IsUiMapEnabled => inputActions != null && inputActions.UI.enabled;

        /// <summary>Whether the <c>UI/Pause</c> performed callback is currently registered.</summary>
        public bool IsPauseCallbackRegistered => isPauseSubscribed;

        /// <summary>Direct access to the generated <see cref="InputSystem_Actions"/> wrapper instance.</summary>
        public InputSystem_Actions Actions => inputActions;

        private void Awake()
        {
            Initialize();
        }

        private void OnEnable()
        {
            Initialize();
            EnableActionMaps();
        }

        private void Update()
        {
            if (Time.timeScale <= 0f)
            {
                return;
            }

            ReadMoveInput();
        }

        private void OnDisable()
        {
            DisableActionMaps();
            currentMoveInput = Vector2.zero;
        }

        private void OnDestroy()
        {
            Shutdown();
        }

        /// <summary>
        /// Initializes the generated <see cref="InputSystem_Actions"/> wrapper, binds <c>UI/Pause</c>,
        /// enables the <c>Gameplay</c> and <c>UI</c> action maps, and subscribes to
        /// <see cref="Application.focusChanged"/>. Safe to call multiple times.
        /// </summary>
        public void Initialize()
        {
            if (inputActions == null)
            {
                inputActions = new InputSystem_Actions();
            }

            if (!isPauseSubscribed)
            {
                inputActions.UI.Pause.performed += HandlePausePerformed;
                isPauseSubscribed = true;
            }

            if (!isDraftHotkeysSubscribed)
            {
                inputActions.UI.Draft1.performed += HandleDraft1Performed;
                inputActions.UI.Draft2.performed += HandleDraft2Performed;
                inputActions.UI.Draft3.performed += HandleDraft3Performed;
                isDraftHotkeysSubscribed = true;
            }

            if (!isFocusSubscribed)
            {
                Application.focusChanged += HandleFocusChanged;
                isFocusSubscribed = true;
            }

            EnableActionMaps();
            isInitialized = true;
        }

        /// <summary>
        /// Unsubscribes all callbacks, disables action maps, and disposes the generated
        /// <see cref="InputSystem_Actions"/> asset to prevent leaks and destructor assertions.
        /// </summary>
        public void Shutdown()
        {
            if (isFocusSubscribed)
            {
                Application.focusChanged -= HandleFocusChanged;
                isFocusSubscribed = false;
            }

            if (inputActions != null)
            {
                if (isPauseSubscribed)
                {
                    inputActions.UI.Pause.performed -= HandlePausePerformed;
                    isPauseSubscribed = false;
                }

                if (isDraftHotkeysSubscribed)
                {
                    inputActions.UI.Draft1.performed -= HandleDraft1Performed;
                    inputActions.UI.Draft2.performed -= HandleDraft2Performed;
                    inputActions.UI.Draft3.performed -= HandleDraft3Performed;
                    isDraftHotkeysSubscribed = false;
                }

                DisableActionMaps();
                if (Application.isPlaying)
                {
                    inputActions.Dispose();
                }
                else if (inputActions.asset != null)
                {
                    UnityEngine.Object.DestroyImmediate(inputActions.asset);
                }

                inputActions = null;
            }

            OnPausePressed = null;
            OnDraftSlotPressed = null;
            currentMoveInput = Vector2.zero;
            isFocused = true;
            isInitialized = false;
        }

        /// <inheritdoc />
        public Vector2 ReadMoveInput()
        {
            if (!isFocused || inputActions == null || !inputActions.Gameplay.enabled)
            {
                currentMoveInput = Vector2.zero;
                return Vector2.zero;
            }

            Vector2 rawInput = inputActions.Gameplay.Move.ReadValue<Vector2>();
            return ApplyRawMoveInput(rawInput);
        }

        /// <summary>
        /// Applies focus gating, deadzone filtering, and diagonal normalization to <paramref name="rawInput"/>,
        /// storing the result in <see cref="CurrentMoveInput"/> with zero heap allocations.
        /// </summary>
        /// <param name="rawInput">Raw 2D movement vector from <c>Gameplay/Move</c>.</param>
        /// <returns>Normalized movement vector, or <see cref="Vector2.zero"/> when unfocused or below deadzone.</returns>
        public Vector2 ApplyRawMoveInput(Vector2 rawInput)
        {
            if (!isFocused)
            {
                currentMoveInput = Vector2.zero;
                return Vector2.zero;
            }

            currentMoveInput = NormalizeMoveInput(rawInput, inputDeadzone);
            return currentMoveInput;
        }

        /// <summary>
        /// Clears the cached <see cref="CurrentMoveInput"/> vector without disabling action maps.
        /// Called when movement is locked so stale buffered direction cannot leak across pauses.
        /// </summary>
        public void ClearMoveInput()
        {
            currentMoveInput = Vector2.zero;
        }

        /// <summary>
        /// Updates focus state when the player switches browser tabs or windows, clearing held movement
        /// input immediately when <paramref name="hasFocus"/> is <c>false</c>.
        /// </summary>
        /// <param name="hasFocus"><c>true</c> if the application currently has focus; otherwise <c>false</c>.</param>
        public void HandleFocusChanged(bool hasFocus)
        {
            isFocused = hasFocus;
            if (!hasFocus)
            {
                currentMoveInput = Vector2.zero;
            }
        }

        /// <summary>
        /// Filters deadzone noise and clamps diagonal movement magnitude to <c>1.0</c> without allocating
        /// heap memory so diagonal movement matches cardinal speed.
        /// </summary>
        /// <param name="rawInput">Raw 2D input vector.</param>
        /// <param name="deadzone">Radial deadzone threshold (defaults to <see cref="DefaultDeadzone"/>).</param>
        /// <returns>
        /// <see cref="Vector2.zero"/> if magnitude is less than or equal to <paramref name="deadzone"/> (or non-finite),
        /// unit-length vector if magnitude exceeds <c>1.0</c>, or <paramref name="rawInput"/> otherwise.
        /// </returns>
        public static Vector2 NormalizeMoveInput(Vector2 rawInput, float deadzone = DefaultDeadzone)
        {
            if (float.IsNaN(rawInput.x) || float.IsNaN(rawInput.y) ||
                float.IsInfinity(rawInput.x) || float.IsInfinity(rawInput.y))
            {
                return Vector2.zero;
            }

            float clampedDeadzone = Mathf.Max(0f, deadzone);
            float sqrMagnitude = rawInput.sqrMagnitude;
            if (sqrMagnitude <= clampedDeadzone * clampedDeadzone)
            {
                return Vector2.zero;
            }

            if (sqrMagnitude > 1f)
            {
                return rawInput / Mathf.Sqrt(sqrMagnitude);
            }

            return rawInput;
        }

        /// <summary>
        /// Checks whether <c>Gameplay/Move</c> contains the specified control binding path.
        /// </summary>
        /// <param name="bindingPath">Input System control path (for example, <c>&lt;Keyboard&gt;/w</c>).</param>
        /// <returns><c>true</c> if a matching binding is present; otherwise <c>false</c>.</returns>
        public bool ContainsMoveBinding(string bindingPath)
        {
            return inputActions != null && ActionContainsBinding(inputActions.Gameplay.Move, bindingPath);
        }

        /// <summary>
        /// Checks whether <c>UI/Pause</c> contains the specified control binding path.
        /// </summary>
        /// <param name="bindingPath">Input System control path (for example, <c>&lt;Keyboard&gt;/escape</c>).</param>
        /// <returns><c>true</c> if a matching binding is present; otherwise <c>false</c>.</returns>
        public bool ContainsPauseBinding(string bindingPath)
        {
            return inputActions != null && ActionContainsBinding(inputActions.UI.Pause, bindingPath);
        }

        private static bool ActionContainsBinding(InputAction action, string bindingPath)
        {
            if (action == null || string.IsNullOrEmpty(bindingPath))
            {
                return false;
            }

            var bindings = action.bindings;
            for (int i = 0; i < bindings.Count; i++)
            {
                InputBinding binding = bindings[i];
                if (string.Equals(binding.path, bindingPath, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(binding.effectivePath, bindingPath, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private void EnableActionMaps()
        {
            if (inputActions == null)
            {
                return;
            }

            if (!inputActions.Gameplay.enabled)
            {
                inputActions.Gameplay.Enable();
            }

            if (!inputActions.UI.enabled)
            {
                inputActions.UI.Enable();
            }
        }

        private void DisableActionMaps()
        {
            if (inputActions == null)
            {
                return;
            }

            if (inputActions.Gameplay.enabled)
            {
                inputActions.Gameplay.Disable();
            }

            if (inputActions.UI.enabled)
            {
                inputActions.UI.Disable();
            }
        }

        private void HandlePausePerformed(InputAction.CallbackContext context)
        {
            OnPausePressed?.Invoke();
        }

        private void HandleDraft1Performed(InputAction.CallbackContext context) => OnDraftSlotPressed?.Invoke(0);
        private void HandleDraft2Performed(InputAction.CallbackContext context) => OnDraftSlotPressed?.Invoke(1);
        private void HandleDraft3Performed(InputAction.CallbackContext context) => OnDraftSlotPressed?.Invoke(2);
    }
}
