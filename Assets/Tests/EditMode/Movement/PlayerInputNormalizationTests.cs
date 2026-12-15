using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using LastSpark.Foundation.Input;
using LastSpark.Foundation.Movement;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Tests.EditMode.Movement
{
    /// <summary>
    /// EditMode verification suite for Story 2-1 (<c>TR-movement-001</c>):
    /// <see cref="PlayerInputReader"/> wrapper bindings (<c>Gameplay/Move</c>, <c>UI/Pause</c>),
    /// zero legacy <c>UnityEngine.Input</c> usage, <c>Application.focusChanged(false)</c> clearing,
    /// <c>0.15</c> deadzone filtering, 8-direction diagonal normalization, and <see cref="PlayerMovement"/>
    /// opposite-key cancellation and <c>flipX</c> facing persistence.
    /// </summary>
    public sealed class PlayerInputNormalizationTests
    {
        private readonly List<Object> createdObjects = new List<Object>();
        private readonly List<PlayerInputReader> createdReaders = new List<PlayerInputReader>();

        private sealed class FakePlayerInputReader : IPlayerInputReader
        {
            public Vector2 NextMoveInput { get; set; }
            public Vector2 CurrentMoveInput { get; private set; }
            public bool IsFocused { get; set; } = true;

            public event Action OnPausePressed;

            public Vector2 ReadMoveInput()
            {
                CurrentMoveInput = IsFocused
                    ? PlayerInputReader.NormalizeMoveInput(NextMoveInput)
                    : Vector2.zero;
                return CurrentMoveInput;
            }

            public void RaisePause()
            {
                OnPausePressed?.Invoke();
            }
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = createdReaders.Count - 1; i >= 0; i--)
            {
                if (createdReaders[i] != null)
                {
                    createdReaders[i].Shutdown();
                }
            }

            createdReaders.Clear();

            for (int i = createdObjects.Count - 1; i >= 0; i--)
            {
                if (createdObjects[i] != null)
                {
                    Object.DestroyImmediate(createdObjects[i]);
                }
            }

            createdObjects.Clear();
        }

        /// <summary>
        /// AC-1: Verifies <see cref="PlayerInputReader"/> initializes the generated
        /// <see cref="InputSystem_Actions"/> wrapper with <c>Gameplay/Move</c> (<c>WASD</c> + Arrow Keys)
        /// and <c>UI/Pause</c> (<c>Escape</c> / <c>P</c>) bindings enabled.
        /// </summary>
        [Test]
        public void PlayerInputReader_Initialize_BindsGameplayMoveAndUiPauseActions()
        {
            // Arrange
            PlayerInputReader reader = CreateInputReader();

            // Act
            reader.Initialize();

            // Assert
            Assert.IsTrue(reader.IsInitialized);
            Assert.IsTrue(reader.IsGameplayMapEnabled);
            Assert.IsTrue(reader.IsUiMapEnabled);
            Assert.IsTrue(reader.IsPauseCallbackRegistered);

            Assert.IsTrue(reader.ContainsMoveBinding("<Keyboard>/w"));
            Assert.IsTrue(reader.ContainsMoveBinding("<Keyboard>/s"));
            Assert.IsTrue(reader.ContainsMoveBinding("<Keyboard>/a"));
            Assert.IsTrue(reader.ContainsMoveBinding("<Keyboard>/d"));
            Assert.IsTrue(reader.ContainsMoveBinding("<Keyboard>/upArrow"));
            Assert.IsTrue(reader.ContainsMoveBinding("<Keyboard>/downArrow"));
            Assert.IsTrue(reader.ContainsMoveBinding("<Keyboard>/leftArrow"));
            Assert.IsTrue(reader.ContainsMoveBinding("<Keyboard>/rightArrow"));

            Assert.IsTrue(reader.ContainsPauseBinding("<Keyboard>/escape"));
            Assert.IsTrue(reader.ContainsPauseBinding("<Keyboard>/p"));
        }

        /// <summary>
        /// AC-1: Verifies zero legacy <c>UnityEngine.Input</c> references exist anywhere inside
        /// runtime scripts under <c>Assets/Scripts</c>.
        /// </summary>
        [Test]
        public void Codebase_AllRuntimeScripts_ContainZeroLegacyUnityEngineInputCalls()
        {
            // Arrange
            string scriptsRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "Scripts"));
            Assert.IsTrue(Directory.Exists(scriptsRoot), $"Expected Scripts directory at {scriptsRoot}");

            string[] csFiles = Directory.GetFiles(scriptsRoot, "*.cs", SearchOption.AllDirectories);
            Assert.IsNotEmpty(csFiles);

            Regex blockCommentRegex = new Regex(@"/\*.*?\*/", RegexOptions.Singleline);
            Regex lineCommentRegex = new Regex(@"//.*?$", RegexOptions.Multiline);
            Regex legacyInputRegex = new Regex(
                @"UnityEngine\.Input\b|\bInput\.(GetAxis|GetAxisRaw|GetButton|GetButtonDown|GetButtonUp|GetKey|GetKeyDown|GetKeyUp|GetMouseButton|GetMouseButtonDown|GetMouseButtonUp|anyKey|anyKeyDown|mousePosition|touches|ResetInputAxes)\b",
                RegexOptions.Compiled);

            List<string> violations = new List<string>();

            // Act
            for (int i = 0; i < csFiles.Length; i++)
            {
                string source = File.ReadAllText(csFiles[i]);
                string withoutComments = blockCommentRegex.Replace(source, string.Empty);
                withoutComments = lineCommentRegex.Replace(withoutComments, string.Empty);

                if (legacyInputRegex.IsMatch(withoutComments))
                {
                    violations.Add(csFiles[i]);
                }
            }

            // Assert
            Assert.IsEmpty(
                violations,
                "Legacy UnityEngine.Input usage is forbidden: " + string.Join(", ", violations));
        }

        /// <summary>
        /// AC-1: Verifies <see cref="PlayerInputReader.HandleFocusChanged"/> immediately clears held
        /// movement input on focus loss and suppresses movement until focus returns.
        /// </summary>
        [Test]
        public void PlayerInputReader_FocusLost_ClearsHeldMoveInputUntilRefocused()
        {
            // Arrange
            PlayerInputReader reader = CreateInputReader();
            reader.Initialize();
            Vector2 heldRight = reader.ApplyRawMoveInput(Vector2.right);
            Assert.AreEqual(Vector2.right, heldRight);
            Assert.IsTrue(reader.IsFocused);

            // Act
            reader.HandleFocusChanged(false);

            // Assert
            Assert.IsFalse(reader.IsFocused);
            Assert.AreEqual(Vector2.zero, reader.CurrentMoveInput);
            Assert.AreEqual(Vector2.zero, reader.ApplyRawMoveInput(new Vector2(1f, 1f)));
            Assert.AreEqual(Vector2.zero, reader.CurrentMoveInput);

            // Act (refocus)
            reader.HandleFocusChanged(true);
            Vector2 resumed = reader.ApplyRawMoveInput(Vector2.up);

            // Assert
            Assert.IsTrue(reader.IsFocused);
            Assert.AreEqual(Vector2.up, resumed);
            Assert.AreEqual(Vector2.up, reader.CurrentMoveInput);
        }

        /// <summary>
        /// AC-1 (Edge Case): Verifies radial deadzone (<c>0.15</c>) filters stick noise and non-finite
        /// values to <see cref="Vector2.zero"/> while preserving inputs above deadzone.
        /// </summary>
        [Test]
        public void NormalizeMoveInput_BelowOrAtDeadzone_ReturnsZeroVector()
        {
            // Arrange / Act / Assert
            Assert.AreEqual(Vector2.zero, PlayerInputReader.NormalizeMoveInput(Vector2.zero));
            Assert.AreEqual(Vector2.zero, PlayerInputReader.NormalizeMoveInput(new Vector2(0.14f, 0f)));
            Assert.AreEqual(Vector2.zero, PlayerInputReader.NormalizeMoveInput(new Vector2(0f, -0.149f)));
            Assert.AreEqual(Vector2.zero, PlayerInputReader.NormalizeMoveInput(new Vector2(0.1f, 0.1f)));
            Assert.AreEqual(Vector2.zero, PlayerInputReader.NormalizeMoveInput(new Vector2(0.15f, 0f)));
            Assert.AreEqual(Vector2.zero, PlayerInputReader.NormalizeMoveInput(new Vector2(float.NaN, 0f)));
            Assert.AreEqual(Vector2.zero, PlayerInputReader.NormalizeMoveInput(new Vector2(0f, float.PositiveInfinity)));

            Vector2 aboveDeadzone = PlayerInputReader.NormalizeMoveInput(new Vector2(0.5f, 0f));
            Assert.AreEqual(0.5f, aboveDeadzone.x, 0.001f);
            Assert.AreEqual(0f, aboveDeadzone.y, 0.001f);
        }

        /// <summary>
        /// AC-2: Verifies all four simultaneous diagonal input combinations normalize to magnitude
        /// <c>1.0 ± 0.001</c> (not <c>1.414</c>) so diagonal speed matches cardinal speed.
        /// </summary>
        [TestCase(1f, 1f)]
        [TestCase(-1f, 1f)]
        [TestCase(1f, -1f)]
        [TestCase(-1f, -1f)]
        public void NormalizeMoveInput_DiagonalInputs_HaveUnitMagnitude(float rawX, float rawY)
        {
            // Arrange
            Vector2 rawDiagonal = new Vector2(rawX, rawY);
            float expectedAxis = Mathf.Sign(rawX) / Mathf.Sqrt(2f);
            float expectedVertical = Mathf.Sign(rawY) / Mathf.Sqrt(2f);

            // Act
            Vector2 normalized = PlayerInputReader.NormalizeMoveInput(rawDiagonal);

            // Assert
            Assert.AreEqual(1.0f, normalized.magnitude, 0.001f);
            Assert.AreEqual(expectedAxis, normalized.x, 0.001f);
            Assert.AreEqual(expectedVertical, normalized.y, 0.001f);
        }

        /// <summary>
        /// AC-3: Verifies opposite-key cancellation (<c>A + D</c> resolving to <c>(0, 0)</c>) produces
        /// <see cref="Vector2.zero"/> movement direction and preserves existing <c>flipX</c> without flicker.
        /// </summary>
        [Test]
        public void PlayerMovement_OppositeKeysCancelled_ZerosDirectionAndPreservesFlipX()
        {
            // Arrange
            PlayerMovement movement = CreatePlayerMovement(out SpriteRenderer spriteRenderer, out FakePlayerInputReader fakeInput);
            spriteRenderer.flipX = false;
            movement.Configure(fakeInput, spriteRenderer);

            // Act: A + D cancels to (0, 0) while facing right
            fakeInput.NextMoveInput = Vector2.zero;
            Vector2 cancelledFacingRight = movement.TickMovementInput();

            // Assert
            Assert.AreEqual(Vector2.zero, cancelledFacingRight);
            Assert.AreEqual(Vector2.zero, movement.CurrentMoveDirection);
            Assert.IsFalse(spriteRenderer.flipX);
            Assert.IsFalse(movement.IsFacingLeft);
            Assert.AreEqual(Vector2.right, movement.FacingDirection);

            // Arrange: Move left so flipX becomes true
            fakeInput.NextMoveInput = Vector2.left;
            movement.TickMovementInput();
            Assert.IsTrue(spriteRenderer.flipX);
            Assert.AreEqual(Vector2.left, movement.FacingDirection);

            // Act: A + D cancels to (0, 0) while facing left
            fakeInput.NextMoveInput = Vector2.zero;
            Vector2 cancelledFacingLeft = movement.TickMovementInput();

            // Assert
            Assert.AreEqual(Vector2.zero, cancelledFacingLeft);
            Assert.AreEqual(Vector2.zero, movement.CurrentMoveDirection);
            Assert.IsTrue(spriteRenderer.flipX);
            Assert.IsTrue(movement.IsFacingLeft);
            Assert.AreEqual(Vector2.left, movement.FacingDirection);
        }

        /// <summary>
        /// AC-3 (Edge Case): Verifies pure vertical (<c>W</c>/<c>S</c>) and idle frames preserve the
        /// last horizontal <c>flipX</c> state while horizontal and diagonal inputs update <c>flipX</c>.
        /// </summary>
        [Test]
        public void PlayerMovement_PureVerticalAndDiagonalInput_UpdatesAndPreservesFlipXCleanly()
        {
            // Arrange
            PlayerMovement movement = CreatePlayerMovement(out SpriteRenderer spriteRenderer, out FakePlayerInputReader fakeInput);
            movement.Configure(fakeInput, spriteRenderer);
            Assert.IsFalse(spriteRenderer.flipX);

            // Act & Assert: Pure vertical up/down while facing right keeps flipX == false
            fakeInput.NextMoveInput = Vector2.up;
            movement.TickMovementInput();
            Assert.AreEqual(Vector2.up, movement.CurrentMoveDirection);
            Assert.IsFalse(spriteRenderer.flipX);

            fakeInput.NextMoveInput = Vector2.down;
            movement.TickMovementInput();
            Assert.AreEqual(Vector2.down, movement.CurrentMoveDirection);
            Assert.IsFalse(spriteRenderer.flipX);

            // Act & Assert: Diagonal up-left (-1, 1) normalizes to unit length and sets flipX = true
            fakeInput.NextMoveInput = new Vector2(-1f, 1f);
            Vector2 upLeft = movement.TickMovementInput();
            Assert.AreEqual(1.0f, upLeft.magnitude, 0.001f);
            Assert.IsTrue(spriteRenderer.flipX);
            Assert.AreEqual(Vector2.left, movement.FacingDirection);

            // Act & Assert: Pure vertical up/down while facing left keeps flipX == true
            fakeInput.NextMoveInput = Vector2.up;
            movement.TickMovementInput();
            Assert.IsTrue(spriteRenderer.flipX);

            fakeInput.NextMoveInput = Vector2.down;
            movement.TickMovementInput();
            Assert.IsTrue(spriteRenderer.flipX);

            // Act & Assert: Diagonal down-right (1, -1) normalizes to unit length and sets flipX = false
            fakeInput.NextMoveInput = new Vector2(1f, -1f);
            Vector2 downRight = movement.TickMovementInput();
            Assert.AreEqual(1.0f, downRight.magnitude, 0.001f);
            Assert.IsFalse(spriteRenderer.flipX);
            Assert.AreEqual(Vector2.right, movement.FacingDirection);
        }

        private PlayerInputReader CreateInputReader()
        {
            var go = new GameObject("TestPlayerInputReader");
            createdObjects.Add(go);
            PlayerInputReader reader = go.AddComponent<PlayerInputReader>();
            createdReaders.Add(reader);
            return reader;
        }

        private PlayerMovement CreatePlayerMovement(out SpriteRenderer spriteRenderer, out FakePlayerInputReader fakeInput)
        {
            var go = new GameObject("TestPlayerMovement");
            createdObjects.Add(go);
            spriteRenderer = go.AddComponent<SpriteRenderer>();
            PlayerMovement movement = go.AddComponent<PlayerMovement>();
            fakeInput = new FakePlayerInputReader();
            return movement;
        }
    }
}
