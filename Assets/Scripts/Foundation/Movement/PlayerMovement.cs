using LastSpark.Foundation.Input;
using UnityEngine;

namespace LastSpark.Foundation.Movement
{
    /// <summary>
    /// Consumes normalized 8-direction movement input from <see cref="IPlayerInputReader"/>
    /// (<see cref="PlayerInputReader"/>), updates <see cref="SpriteRenderer.flipX"/> and
    /// <see cref="FacingDirection"/> only when horizontal input exceeds <see cref="FacingFlipDeadzoneX"/>,
    /// clamps <c>effective_move_speed</c> to <c>[2.5, 11.0]</c> u/s, and drives a zero-friction continuous
    /// <see cref="Rigidbody2D"/> via <see cref="Rigidbody2D.linearVelocity"/> under a <c>0.05s</c> timestep clamp.
    /// </summary>
    /// <remarks>
    /// All state is stored per-instance (no mutable static fields) for Unity 6.6 skipped Domain Reload
    /// compatibility. Story 2-2 extends this component with <c>effective_move_speed</c> clamping and
    /// <c>Box2D</c> arena wall-slide; Story 2-3 adds <c>LockMovement(bool)</c> gating.
    /// </remarks>
    /// <example>
    /// <code>
    /// var player = new GameObject("Player");
    /// var reader = player.AddComponent&lt;PlayerInputReader&gt;();
    /// var spriteRenderer = player.AddComponent&lt;SpriteRenderer&gt;();
    /// var movement = player.AddComponent&lt;PlayerMovement&gt;();
    /// movement.Configure(reader, spriteRenderer);
    /// movement.ApplyMoveInput(new Vector2(-1f, 0f)); // spriteRenderer.flipX == true
    /// movement.SetPassiveSpeedBonus(0.10f);
    /// movement.SetSurgeSpeedBonus(0.15f);
    /// movement.StepPhysics(Time.fixedDeltaTime);
    /// </code>
    /// </example>
    public sealed class PlayerMovement : MonoBehaviour
    {
        /// <summary>Minimum horizontal input magnitude required to flip sprite facing.</summary>
        public const float FacingFlipDeadzoneX = 0.01f;

        /// <summary>Default base movement speed in world units per second.</summary>
        public const float DefaultBaseMoveSpeed = 5.5f;

        /// <summary>Minimum allowed effective movement speed floor in world units per second.</summary>
        public const float MinMoveSpeed = 2.5f;

        /// <summary>Maximum allowed effective movement speed ceiling in world units per second.</summary>
        public const float MaxMoveSpeed = 11.0f;

        /// <summary>Maximum allowed physics/simulation delta time step in seconds.</summary>
        public const float MaxDeltaTime = 0.05f;

        /// <summary>Default player <see cref="CircleCollider2D"/> radius in world units.</summary>
        public const float DefaultPlayerColliderRadius = 0.5f;

        /// <summary>Physics2D layer name assigned to the player GameObject when present in TagManager.</summary>
        public const string PlayerLayerName = "Player";

        [Header("Dependencies")]
        [SerializeField]
        private PlayerInputReader inputReader;

        [SerializeField]
        private SpriteRenderer spriteRenderer;

        [Header("Movement Tuning")]
        [SerializeField]
        private float baseMoveSpeed = DefaultBaseMoveSpeed;

        [SerializeField]
        private float playerColliderRadius = DefaultPlayerColliderRadius;

        [Header("Physics")]
        [SerializeField]
        private Rigidbody2D body2D;

        [SerializeField]
        private CircleCollider2D bodyCollider;

        [SerializeField]
        private PhysicsMaterial2D zeroFrictionMaterial;

        private IPlayerInputReader activeInputReader;
        private Vector2 currentMoveDirection;
        private Vector2 facingDirection = Vector2.right;
        private float passiveSpeedBonus;
        private float surgeSpeedBonus;
        private float slowMultiplier = 1f;
        private float lastClampedDeltaTime;
        private PhysicsMaterial2D ownedRuntimeMaterial;
        private bool physicsConfigured;
        private float animClock;
        private Transform lanternLightTransform;
        private UnityEngine.Rendering.Universal.Light2D lanternLight2D;
        private float baseLanternIntensity = 1.6f;
        private bool lanternLightResolved;

        /// <summary>Current normalized 2D movement direction.</summary>
        public Vector2 CurrentMoveDirection => currentMoveDirection;

        /// <summary>Last horizontal facing direction (<see cref="Vector2.right"/> or <see cref="Vector2.left"/>).</summary>
        public Vector2 FacingDirection => facingDirection;

        /// <summary>Whether the player sprite is currently facing left.</summary>
        public bool IsFacingLeft => spriteRenderer != null ? spriteRenderer.flipX : facingDirection.x < 0f;

        /// <summary>Target sprite renderer whose <c>flipX</c> reflects horizontal facing.</summary>
        public SpriteRenderer SpriteRenderer => spriteRenderer;

        /// <summary>Configured base movement speed in world units per second.</summary>
        public float BaseMoveSpeed => baseMoveSpeed;

        /// <summary>Current passive additive speed bonus (for example <c>0.15f</c> for +15%).</summary>
        public float PassiveSpeedBonus => passiveSpeedBonus;

        /// <summary>Current surge additive speed bonus (for example <c>0.15f</c> during Last-Breath Surge).</summary>
        public float SurgeSpeedBonus => surgeSpeedBonus;

        /// <summary>Current slow multiplier applied after additive bonuses (<c>1.0f</c> when un-slowed).</summary>
        public float SlowMultiplier => slowMultiplier;

        /// <summary>Current clamped effective movement speed within <c>[2.5, 11.0]</c> u/s.</summary>
        public float EffectiveMoveSpeed => ComputeEffectiveMoveSpeed();

        /// <summary>Most recent clamped simulation delta time recorded by <see cref="StepPhysics"/>.</summary>
        public float LastClampedDeltaTime => lastClampedDeltaTime;

        /// <summary>Cached <see cref="Rigidbody2D"/> driving continuous zero-friction wall-sliding.</summary>
        public Rigidbody2D Body2D => body2D;

        /// <summary>Cached <see cref="CircleCollider2D"/> representing the player's collision hull.</summary>
        public CircleCollider2D BodyCollider => bodyCollider;

        /// <summary>Zero-friction <see cref="PhysicsMaterial2D"/> assigned to the player collider.</summary>
        public PhysicsMaterial2D ZeroFrictionMaterial => zeroFrictionMaterial;

        /// <summary>Whether player movement is currently locked by <see cref="LockMovement"/> (for Pause/Draft/EndRun).</summary>
        public bool IsMovementLocked { get; private set; }

        private void Awake()
        {
            if (inputReader == null)
            {
                TryGetComponent(out inputReader);
            }

            if (activeInputReader == null)
            {
                activeInputReader = inputReader;
            }

            if (spriteRenderer == null)
            {
                TryGetComponent(out spriteRenderer);
            }

            SyncFacingFromSpriteRenderer();
            EnsurePhysicsConfigured();
        }

        private void Update()
        {
            if (IsMovementLocked || Time.timeScale <= 0f)
            {
                return;
            }

            TickMovementInput();
            TickVisualAnimation(Time.deltaTime);
        }

        private void FixedUpdate()
        {
            if (IsMovementLocked)
            {
                if (body2D != null)
                {
                    body2D.linearVelocity = Vector2.zero;
                }

                return;
            }

            StepPhysics(Time.fixedDeltaTime);
        }

        private void OnDestroy()
        {
            if (ownedRuntimeMaterial != null)
            {
                if (bodyCollider != null && ReferenceEquals(bodyCollider.sharedMaterial, ownedRuntimeMaterial))
                {
                    bodyCollider.sharedMaterial = null;
                }

                if (body2D != null && ReferenceEquals(body2D.sharedMaterial, ownedRuntimeMaterial))
                {
                    body2D.sharedMaterial = null;
                }

                if (ReferenceEquals(zeroFrictionMaterial, ownedRuntimeMaterial))
                {
                    zeroFrictionMaterial = null;
                }

                if (Application.isPlaying)
                {
                    Destroy(ownedRuntimeMaterial);
                }
                else
                {
                    DestroyImmediate(ownedRuntimeMaterial);
                }

                ownedRuntimeMaterial = null;
            }

            physicsConfigured = false;
        }

        /// <summary>
        /// Injects the input reader and optional <see cref="SpriteRenderer"/> dependency for runtime wiring
        /// or deterministic unit testing.
        /// </summary>
        /// <param name="reader">Input reader supplying normalized movement vectors.</param>
        /// <param name="targetSpriteRenderer">Optional sprite renderer to control <c>flipX</c>.</param>
        public void Configure(IPlayerInputReader reader, SpriteRenderer targetSpriteRenderer = null)
        {
            activeInputReader = reader;

            if (targetSpriteRenderer != null)
            {
                spriteRenderer = targetSpriteRenderer;
            }
            else if (spriteRenderer == null)
            {
                TryGetComponent(out spriteRenderer);
            }

            SyncFacingFromSpriteRenderer();
        }

        /// <summary>
        /// Locks or unlocks player movement without disabling the <c>Gameplay</c> action map per ADR-0005.
        /// Locking clears <see cref="CurrentMoveDirection"/>, clears cached input on
        /// <see cref="PlayerInputReader"/>, and zeroes <see cref="Rigidbody2D.linearVelocity"/>.
        /// Unlocking clears stale direction, explicitly re-polls <see cref="IPlayerInputReader.ReadMoveInput"/>,
        /// and syncs <see cref="Rigidbody2D.linearVelocity"/> immediately so held or released keys never drift.
        /// </summary>
        /// <param name="locked"><c>true</c> to freeze player movement; <c>false</c> to re-poll and resume.</param>
        public void LockMovement(bool locked)
        {
            if (body2D == null)
            {
                TryGetComponent(out body2D);
            }

            IPlayerInputReader reader = ResolveActiveInputReader();

            if (locked)
            {
                IsMovementLocked = true;
                currentMoveDirection = Vector2.zero;
                transform.localScale = Vector3.one;

                if (reader is PlayerInputReader concreteReader)
                {
                    concreteReader.ClearMoveInput();
                }

                if (body2D != null)
                {
                    body2D.linearVelocity = Vector2.zero;
                }

                return;
            }

            IsMovementLocked = false;
            currentMoveDirection = Vector2.zero;

            Vector2 repolled = reader != null ? reader.ReadMoveInput() : Vector2.zero;
            ApplyMoveInput(repolled);

            if (body2D != null)
            {
                body2D.linearVelocity = currentMoveDirection * ComputeEffectiveMoveSpeed();
            }
        }

        /// <summary>
        /// Polls the configured <see cref="IPlayerInputReader"/> once and applies normalized movement and
        /// horizontal facing updates without allocating heap memory.
        /// </summary>
        /// <returns>The resulting normalized <see cref="CurrentMoveDirection"/>.</returns>
        public Vector2 TickMovementInput()
        {
            if (IsMovementLocked)
            {
                currentMoveDirection = Vector2.zero;
                return Vector2.zero;
            }

            IPlayerInputReader reader = ResolveActiveInputReader();
            Vector2 moveInput = reader != null ? reader.ReadMoveInput() : Vector2.zero;
            return ApplyMoveInput(moveInput);
        }

        /// <summary>
        /// Normalizes <paramref name="rawInput"/>, stores <see cref="CurrentMoveDirection"/>, and updates
        /// <see cref="SpriteRenderer.flipX"/> only when horizontal input exceeds
        /// <see cref="FacingFlipDeadzoneX"/>.
        /// </summary>
        /// <param name="rawInput">Raw or pre-normalized 2D movement input.</param>
        /// <returns>The normalized movement direction stored in <see cref="CurrentMoveDirection"/>.</returns>
        public Vector2 ApplyMoveInput(Vector2 rawInput)
        {
            if (IsMovementLocked)
            {
                currentMoveDirection = Vector2.zero;
                return Vector2.zero;
            }

            currentMoveDirection = PlayerInputReader.NormalizeMoveInput(rawInput);
            UpdateFacing(currentMoveDirection);
            return currentMoveDirection;
        }

        /// <summary>
        /// Sets the base movement speed in world units per second, sanitizing non-finite values.
        /// </summary>
        /// <param name="speed">Base movement speed in u/s.</param>
        public void SetBaseMoveSpeed(float speed)
        {
            baseMoveSpeed = IsFinite(speed) ? Mathf.Max(0f, speed) : 0f;
        }

        /// <summary>
        /// Sets the additive passive speed bonus (for example <c>0.10f</c> for +10%), sanitizing non-finite values.
        /// </summary>
        /// <param name="bonus">Additive passive speed bonus.</param>
        public void SetPassiveSpeedBonus(float bonus)
        {
            passiveSpeedBonus = IsFinite(bonus) ? bonus : 0f;
        }

        /// <summary>
        /// Sets the additive Last-Breath Surge speed bonus (for example <c>0.15f</c> for +15%), sanitizing non-finite values.
        /// </summary>
        /// <param name="bonus">Additive surge speed bonus.</param>
        public void SetSurgeSpeedBonus(float bonus)
        {
            surgeSpeedBonus = IsFinite(bonus) ? bonus : 0f;
        }

        /// <summary>
        /// Sets the slow multiplier applied to player movement speed, sanitizing non-finite values so
        /// zero, negative, or invalid multipliers cleanly clamp to <see cref="MinMoveSpeed"/>.
        /// </summary>
        /// <param name="multiplier">Slow multiplier (<c>1.0f</c> for no slow).</param>
        public void SetSlowMultiplier(float multiplier)
        {
            slowMultiplier = IsFinite(multiplier) ? multiplier : 0f;
        }

        /// <summary>
        /// Resets runtime speed modifiers (<see cref="PassiveSpeedBonus"/>, <see cref="SurgeSpeedBonus"/>,
        /// and <see cref="SlowMultiplier"/>) to their baseline values for a new run.
        /// </summary>
        public void ResetRunModifiers()
        {
            passiveSpeedBonus = 0f;
            surgeSpeedBonus = 0f;
            slowMultiplier = 1f;
        }

        /// <summary>
        /// Computes the current clamped <c>effective_move_speed</c> from this instance's configured
        /// base speed and runtime modifiers.
        /// </summary>
        /// <returns>Clamped movement speed within <c>[2.5, 11.0]</c> u/s.</returns>
        public float ComputeEffectiveMoveSpeed()
        {
            return ComputeEffectiveMoveSpeed(baseMoveSpeed, passiveSpeedBonus, surgeSpeedBonus, slowMultiplier);
        }

        /// <summary>
        /// Computes <c>effective_move_speed</c> clamped strictly to <c>[MinMoveSpeed, MaxMoveSpeed]</c>
        /// (<c>[2.5, 11.0]</c> u/s) with <c>NaN</c>/<c>Infinity</c> guards and safe flooring for
        /// zero or negative <paramref name="slowMultiplier"/>.
        /// </summary>
        /// <param name="baseSpeed">Base speed in u/s (default <c>5.5f</c>).</param>
        /// <param name="passiveSpeedBonus">Additive passive speed bonus.</param>
        /// <param name="surgeSpeedBonus">Additive surge speed bonus.</param>
        /// <param name="slowMultiplier">Multiplicative slow factor (<c>1.0f</c> when un-slowed).</param>
        /// <returns>Clamped movement speed within <c>[2.5, 11.0]</c> u/s.</returns>
        public static float ComputeEffectiveMoveSpeed(
            float baseSpeed,
            float passiveSpeedBonus,
            float surgeSpeedBonus,
            float slowMultiplier)
        {
            if (!IsFinite(baseSpeed) ||
                !IsFinite(passiveSpeedBonus) ||
                !IsFinite(surgeSpeedBonus) ||
                !IsFinite(slowMultiplier))
            {
                return MinMoveSpeed;
            }

            float rawSpeed = baseSpeed * (1f + passiveSpeedBonus + surgeSpeedBonus) * slowMultiplier;
            if (float.IsNaN(rawSpeed) || float.IsNegativeInfinity(rawSpeed))
            {
                return MinMoveSpeed;
            }

            if (float.IsPositiveInfinity(rawSpeed))
            {
                return MaxMoveSpeed;
            }

            return Mathf.Clamp(rawSpeed, MinMoveSpeed, MaxMoveSpeed);
        }

        /// <summary>
        /// Clamps a raw delta time step to <c>[0f, MaxDeltaTime]</c> (<c>0.05s</c>), returning <c>0f</c>
        /// for negative or non-finite values.
        /// </summary>
        /// <param name="rawDeltaTime">Unclamped simulation delta time in seconds.</param>
        /// <returns>Clamped delta time in seconds within <c>[0f, 0.05f]</c>.</returns>
        public static float ClampDeltaTime(float rawDeltaTime)
        {
            if (!IsFinite(rawDeltaTime) || rawDeltaTime <= 0f)
            {
                return 0f;
            }

            return rawDeltaTime > MaxDeltaTime ? MaxDeltaTime : rawDeltaTime;
        }

        /// <summary>
        /// Clamps <paramref name="rawDeltaTime"/> to <see cref="MaxDeltaTime"/> (<c>0.05s</c>) and writes
        /// <see cref="Rigidbody2D.linearVelocity"/> using <see cref="CurrentMoveDirection"/> and
        /// <see cref="ComputeEffectiveMoveSpeed()"/> with zero heap allocations.
        /// </summary>
        /// <param name="rawDeltaTime">Frame or fixed timestep delta time in seconds.</param>
        public void StepPhysics(float rawDeltaTime)
        {
            EnsurePhysicsConfigured();

            float clampedDeltaTime = ClampDeltaTime(rawDeltaTime);
            lastClampedDeltaTime = clampedDeltaTime;

            if (body2D == null)
            {
                return;
            }

            if (IsMovementLocked || clampedDeltaTime <= 0f)
            {
                body2D.linearVelocity = Vector2.zero;
                return;
            }

            float effectiveSpeed = ComputeEffectiveMoveSpeed();
            body2D.linearVelocity = currentMoveDirection * effectiveSpeed;
        }

        /// <summary>
        /// Ensures <see cref="Rigidbody2D"/>, <see cref="CircleCollider2D"/>, zero-friction
        /// <see cref="PhysicsMaterial2D"/>, and the <c>Player</c> layer are configured per ADR-0001.
        /// </summary>
        public void EnsurePhysicsConfigured()
        {
            if (physicsConfigured &&
                body2D != null &&
                bodyCollider != null &&
                bodyCollider.sharedMaterial != null)
            {
                return;
            }

            if (body2D == null && !TryGetComponent(out body2D))
            {
                body2D = gameObject.AddComponent<Rigidbody2D>();
            }

            if (bodyCollider == null && !TryGetComponent(out bodyCollider))
            {
                bodyCollider = gameObject.AddComponent<CircleCollider2D>();
            }

            PhysicsMaterial2D resolvedMaterial = zeroFrictionMaterial;
            if (resolvedMaterial == null)
            {
                if (ownedRuntimeMaterial == null)
                {
                    ownedRuntimeMaterial = new PhysicsMaterial2D("RuntimePlayerZeroFriction2D")
                    {
                        friction = 0f,
                        bounciness = 0f,
                        frictionCombine = PhysicsMaterialCombine2D.Minimum,
                        bounceCombine = PhysicsMaterialCombine2D.Minimum
                    };
                }

                resolvedMaterial = ownedRuntimeMaterial;
            }

            body2D.bodyType = RigidbodyType2D.Dynamic;
            body2D.gravityScale = 0f;
            body2D.constraints = RigidbodyConstraints2D.FreezeRotation;
            body2D.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
            body2D.linearDamping = 0f;
            body2D.angularDamping = 0f;
            body2D.interpolation = RigidbodyInterpolation2D.Interpolate;
            body2D.sharedMaterial = resolvedMaterial;

            float radius = IsFinite(playerColliderRadius) && playerColliderRadius > 0f
                ? playerColliderRadius
                : DefaultPlayerColliderRadius;
            bodyCollider.isTrigger = false;
            bodyCollider.radius = radius;
            bodyCollider.offset = Vector2.zero;
            bodyCollider.sharedMaterial = resolvedMaterial;

            int playerLayer = LayerMask.NameToLayer(PlayerLayerName);
            if (playerLayer >= 0)
            {
                gameObject.layer = playerLayer;
            }

            physicsConfigured = true;
        }

        private void UpdateFacing(Vector2 moveDirection)
        {
            if (moveDirection.x < -FacingFlipDeadzoneX)
            {
                facingDirection = Vector2.left;
                if (spriteRenderer != null)
                {
                    spriteRenderer.flipX = true;
                }
            }
            else if (moveDirection.x > FacingFlipDeadzoneX)
            {
                facingDirection = Vector2.right;
                if (spriteRenderer != null)
                {
                    spriteRenderer.flipX = false;
                }
            }
        }

        private void SyncFacingFromSpriteRenderer()
        {
            if (spriteRenderer != null)
            {
                facingDirection = spriteRenderer.flipX ? Vector2.left : Vector2.right;
            }
        }

        private IPlayerInputReader ResolveActiveInputReader()
        {
            if (IsReaderAlive(activeInputReader))
            {
                return activeInputReader;
            }

            return IsReaderAlive(inputReader) ? inputReader : null;
        }

        private static bool IsReaderAlive(IPlayerInputReader candidate)
        {
            return candidate != null && (!(candidate is Object unityObj) || unityObj != null);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private void TickVisualAnimation(float rawDeltaTime)
        {
            float dt = ClampDeltaTime(rawDeltaTime);
            if (dt <= 0f)
            {
                return;
            }

            animClock += dt;
            bool isMoving = currentMoveDirection.sqrMagnitude > 0.0001f;

            float scaleX;
            float scaleY;
            if (isMoving)
            {
                float stride = Mathf.Abs(Mathf.Sin(animClock * 11f));
                scaleY = 0.96f + stride * 0.10f;
                scaleX = 1.04f - stride * 0.08f;
            }
            else
            {
                float breath = Mathf.Sin(animClock * 2.8f);
                scaleY = 1f + breath * 0.045f;
                scaleX = 1f - breath * 0.03f;
            }

            transform.localScale = new Vector3(scaleX, scaleY, 1f);

            if (!lanternLightResolved)
            {
                lanternLightResolved = true;
                Transform child = transform.Find("LanternLight2D");
                if (child != null)
                {
                    lanternLightTransform = child;
                    child.TryGetComponent(out lanternLight2D);
                    if (lanternLight2D != null)
                    {
                        baseLanternIntensity = lanternLight2D.intensity;
                    }
                }
            }

            if (lanternLightTransform != null)
            {
                float dirSign = IsFacingLeft ? -1f : 1f;
                float swayY = isMoving ? Mathf.Sin(animClock * 11f) * 0.08f : Mathf.Sin(animClock * 2.8f) * 0.03f;
                lanternLightTransform.localPosition = new Vector3(0.25f * dirSign, 0.05f + swayY, 0f);
            }

            if (lanternLight2D != null)
            {
                lanternLight2D.intensity = baseLanternIntensity + 0.14f * Mathf.Sin(animClock * 7.5f);
            }
        }
    }
}
