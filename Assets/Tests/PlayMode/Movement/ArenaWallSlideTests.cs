using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using LastSpark.Foundation.Input;
using LastSpark.Foundation.Movement;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;
using Object = UnityEngine.Object;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Game.Tests.PlayMode.Movement
{
    /// <summary>
    /// PlayMode verification suite for Story 2-2 (<c>TR-movement-002</c>, <c>ADR-0001</c>):
    /// <c>effective_move_speed</c> clamping (<c>[2.5, 11.0]</c> u/s), closed <c>48x32</c> Box2D
    /// diagonal wall-sliding without tunneling, <c>dt &lt;= 0.05s</c> clamping, and strict
    /// <see cref="Rigidbody2D.linearVelocity"/> usage.
    /// </summary>
    public sealed class ArenaWallSlideTests
    {
        private readonly List<Object> spawnedObjects = new List<Object>();
        private float? savedFixedDeltaTime;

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

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (savedFixedDeltaTime.HasValue)
            {
                Time.fixedDeltaTime = savedFixedDeltaTime.Value;
                savedFixedDeltaTime = null;
            }

            for (int i = spawnedObjects.Count - 1; i >= 0; i--)
            {
                if (spawnedObjects[i] != null)
                {
                    Object.Destroy(spawnedObjects[i]);
                }
            }

            spawnedObjects.Clear();
            yield return null;
        }

        /// <summary>
        /// AC-1: Verifies <see cref="PlayerMovement.ComputeEffectiveMoveSpeed(float, float, float, float)"/>
        /// clamps extreme slow, zero/negative slow multipliers, high speed buffs, and non-finite inputs
        /// strictly to <c>[2.5, 11.0]</c> u/s.
        /// </summary>
        [Test]
        public void ComputeEffectiveMoveSpeed_SlowAndBuffExtremes_ClampsWithinRange()
        {
            // Arrange / Act
            float extremeSlow = PlayerMovement.ComputeEffectiveMoveSpeed(5.5f, 0f, 0f, 0.2f);
            float zeroSlow = PlayerMovement.ComputeEffectiveMoveSpeed(5.5f, 0f, 0f, 0f);
            float negativeSlow = PlayerMovement.ComputeEffectiveMoveSpeed(5.5f, 0f, 0f, -1f);
            float highBuff = PlayerMovement.ComputeEffectiveMoveSpeed(5.5f, 0.8f, 0.4f, 1.0f);
            float midRange = PlayerMovement.ComputeEffectiveMoveSpeed(5.5f, 0.1f, 0.15f, 1.0f);
            float nanGuard = PlayerMovement.ComputeEffectiveMoveSpeed(5.5f, float.NaN, 0f, 1.0f);
            float infGuard = PlayerMovement.ComputeEffectiveMoveSpeed(5.5f, 0f, float.PositiveInfinity, 1.0f);

            // Assert
            Assert.AreEqual(2.5f, extremeSlow, 0.0001f);
            Assert.AreEqual(2.5f, zeroSlow, 0.0001f);
            Assert.AreEqual(2.5f, negativeSlow, 0.0001f);
            Assert.AreEqual(11.0f, highBuff, 0.0001f);
            Assert.AreEqual(6.875f, midRange, 0.0001f);
            Assert.IsFalse(float.IsNaN(nanGuard) || float.IsInfinity(nanGuard));
            Assert.AreEqual(2.5f, nanGuard, 0.0001f);
            Assert.IsFalse(float.IsNaN(infGuard) || float.IsInfinity(infGuard));
            Assert.AreEqual(2.5f, infGuard, 0.0001f);
        }

        /// <summary>
        /// AC-1: Verifies <see cref="PlayerMovement"/> instance speed setters, <see cref="PlayerMovement.EffectiveMoveSpeed"/>,
        /// and <see cref="PlayerMovement.ResetRunModifiers"/> behave deterministically without allocations.
        /// </summary>
        [UnityTest]
        public IEnumerator PlayerMovement_SettersAndResetRunModifiers_ComputeAndResetEffectiveSpeed()
        {
            // Arrange
            PlayerMovement movement = CreatePlayerMovement(out FakePlayerInputReader _);
            yield return null;

            // Act & Assert (initial)
            Assert.AreEqual(5.5f, movement.EffectiveMoveSpeed, 0.0001f);

            // Act & Assert (extreme slow)
            movement.SetBaseMoveSpeed(5.5f);
            movement.SetSlowMultiplier(0.2f);
            Assert.AreEqual(2.5f, movement.EffectiveMoveSpeed, 0.0001f);

            // Act & Assert (high buff)
            movement.SetSlowMultiplier(1.0f);
            movement.SetPassiveSpeedBonus(0.8f);
            movement.SetSurgeSpeedBonus(0.4f);
            Assert.AreEqual(11.0f, movement.EffectiveMoveSpeed, 0.0001f);

            // Act & Assert (reset)
            movement.ResetRunModifiers();
            Assert.AreEqual(0f, movement.PassiveSpeedBonus, 0.0001f);
            Assert.AreEqual(0f, movement.SurgeSpeedBonus, 0.0001f);
            Assert.AreEqual(1f, movement.SlowMultiplier, 0.0001f);
            Assert.AreEqual(5.5f, movement.EffectiveMoveSpeed, 0.0001f);
        }

        /// <summary>
        /// AC-2: Verifies holding diagonal <c>W + D</c> at the right edge (<c>x = 23.5</c>) of the
        /// <c>48x32</c> closed <see cref="ArenaBounds"/> for <c>1.0s</c> slides smoothly upward
        /// (<c>y &gt;= 3.5</c>) without sticking or tunneling past <c>x &lt;= 23.505</c>.
        /// </summary>
        [UnityTest]
        public IEnumerator ArenaBounds_DiagonalInputAtRightEdge_SlidesSmoothlyAlongWallWithoutTunneling()
        {
            // Arrange
            ArenaBounds arena = CreateArenaBounds();
            PlayerMovement movement = CreatePlayerMovement(out FakePlayerInputReader fakeInput);
            yield return null;

            Assert.AreEqual(0, arena.GetComponentsInChildren<Rigidbody2D>(true).Length,
                "ArenaBounds must contain zero Rigidbody2D components.");
            Assert.AreEqual(4, arena.GetComponentsInChildren<BoxCollider2D>(true).Length,
                "ArenaBounds must contain exactly 4 outer perimeter BoxCollider2D walls.");

            Vector2 startPosition = new Vector2(23.5f, 0f);
            PlacePlayerAt(movement, startPosition);

            Vector2 diagonalUpRight = new Vector2(1f, 1f);
            fakeInput.NextMoveInput = diagonalUpRight;
            movement.ApplyMoveInput(diagonalUpRight);

            int fixedSteps = Mathf.CeilToInt(1.0f / Time.fixedDeltaTime);

            // Act
            for (int i = 0; i < fixedSteps; i++)
            {
                yield return new WaitForFixedUpdate();
                Vector2 stepPos = movement.Body2D.position;
                Assert.LessOrEqual(stepPos.x, 23.505f, $"Player tunneled past right wall at step {i}: x={stepPos.x}");
            }

            Vector2 finalPosition = movement.Body2D.position;

            // Assert
            Assert.LessOrEqual(finalPosition.x, 23.505f, "Player X exceeded right arena inner boundary.");
            Assert.GreaterOrEqual(finalPosition.x, 23.45f, "Player bounced unexpectedly away from right wall.");
            Assert.GreaterOrEqual(finalPosition.y, 3.5f, "Player stuck instead of sliding smoothly along right wall.");
        }

        /// <summary>
        /// AC-2 (Edge Case): Verifies diagonal movement into the top-right corner from <c>(23.5, 15.0)</c>
        /// advances smoothly along the wall into the corner without snagging or tunneling past
        /// <c>x &lt;= 23.505, y &lt;= 15.505</c>.
        /// </summary>
        [UnityTest]
        public IEnumerator ArenaBounds_DiagonalInputNearCorner_AdvancesSmoothlyWithoutTunneling()
        {
            // Arrange
            CreateArenaBounds();
            PlayerMovement movement = CreatePlayerMovement(out FakePlayerInputReader fakeInput);
            yield return null;

            Vector2 startPosition = new Vector2(23.5f, 15.0f);
            PlacePlayerAt(movement, startPosition);

            Vector2 diagonalUpRight = new Vector2(1f, 1f);
            fakeInput.NextMoveInput = diagonalUpRight;
            movement.ApplyMoveInput(diagonalUpRight);

            int fixedSteps = Mathf.CeilToInt(0.5f / Time.fixedDeltaTime);

            // Act
            for (int i = 0; i < fixedSteps; i++)
            {
                yield return new WaitForFixedUpdate();
                Vector2 stepPos = movement.Body2D.position;
                Assert.LessOrEqual(stepPos.x, 23.505f, $"Corner tunnel X at step {i}: x={stepPos.x}");
                Assert.LessOrEqual(stepPos.y, 15.505f, $"Corner tunnel Y at step {i}: y={stepPos.y}");
            }

            Vector2 finalPosition = movement.Body2D.position;

            // Assert
            Assert.LessOrEqual(finalPosition.x, 23.505f);
            Assert.LessOrEqual(finalPosition.y, 15.505f);
            Assert.GreaterOrEqual(finalPosition.y, 15.45f, "Player snagged before sliding into top-right corner.");
        }

        /// <summary>
        /// ADR-0001 Validation Criteria: Verifies Continuous Box2D wall-slide at clamped max speed
        /// (<c>11.0</c> u/s) and <c>dt = 0.05s</c> fixed step does not tunnel through <c>(+23.5, +15.5)</c>.
        /// </summary>
        [UnityTest]
        public IEnumerator ArenaBounds_MaxSpeed11AtDt005_SlidesCornerWithoutTunneling()
        {
            // Arrange
            savedFixedDeltaTime = Time.fixedDeltaTime;
            Time.fixedDeltaTime = PlayerMovement.MaxDeltaTime;

            CreateArenaBounds();
            PlayerMovement movement = CreatePlayerMovement(out FakePlayerInputReader fakeInput);
            movement.SetPassiveSpeedBonus(0.8f);
            movement.SetSurgeSpeedBonus(0.4f);
            Assert.AreEqual(PlayerMovement.MaxMoveSpeed, movement.EffectiveMoveSpeed, 0.0001f);
            yield return null;

            PlacePlayerAt(movement, new Vector2(23.5f, 13.0f));
            Vector2 diagonalUpRight = new Vector2(1f, 1f);
            fakeInput.NextMoveInput = diagonalUpRight;
            movement.ApplyMoveInput(diagonalUpRight);

            int fixedSteps = Mathf.CeilToInt(0.6f / Time.fixedDeltaTime);

            // Act
            for (int i = 0; i < fixedSteps; i++)
            {
                yield return new WaitForFixedUpdate();
                Vector2 stepPos = movement.Body2D.position;
                Assert.LessOrEqual(stepPos.x, 23.505f, $"Max-speed CCD tunnel X at step {i}: x={stepPos.x}");
                Assert.LessOrEqual(stepPos.y, 15.505f, $"Max-speed CCD tunnel Y at step {i}: y={stepPos.y}");
            }

            Vector2 finalPosition = movement.Body2D.position;

            // Assert
            Assert.LessOrEqual(finalPosition.x, 23.505f);
            Assert.LessOrEqual(finalPosition.y, 15.505f);
            Assert.GreaterOrEqual(finalPosition.y, 15.45f, "Max-speed player snagged before reaching corner.");
        }

#if UNITY_EDITOR
        /// <summary>
        /// AC-2 (Asset Verification): Verifies <c>ZeroFriction2D.physicsMaterial2D</c> and
        /// <c>ArenaBounds.prefab</c> load cleanly with zero-friction/zero-bounciness settings and
        /// exact <c>48x32</c> outer perimeter wall alignment on the <c>ArenaBounds</c> layer.
        /// </summary>
        [Test]
        public void BuiltArenaAssets_ZeroFrictionMaterialAndPrefab_LoadWithExpectedSettings()
        {
            // Arrange
            const string materialPath = "Assets/Settings/Physics/ZeroFriction2D.physicsMaterial2D";
            const string prefabPath = "Assets/Prefabs/Arena/ArenaBounds.prefab";

            // Act
            PhysicsMaterial2D material = AssetDatabase.LoadAssetAtPath<PhysicsMaterial2D>(materialPath);
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);

            // Assert material
            Assert.IsNotNull(material, $"Expected PhysicsMaterial2D asset at '{materialPath}'.");
            Assert.AreEqual(0f, material.friction, 0.0001f);
            Assert.AreEqual(0f, material.bounciness, 0.0001f);
            Assert.AreEqual(PhysicsMaterialCombine2D.Minimum, material.frictionCombine);
            Assert.AreEqual(PhysicsMaterialCombine2D.Minimum, material.bounceCombine);

            // Assert prefab
            Assert.IsNotNull(prefab, $"Expected ArenaBounds prefab at '{prefabPath}'.");
            ArenaBounds bounds = prefab.GetComponent<ArenaBounds>();
            Assert.IsNotNull(bounds);
            Assert.AreEqual(24f, bounds.HalfWidth, 0.0001f);
            Assert.AreEqual(16f, bounds.HalfHeight, 0.0001f);
            Assert.AreEqual(0, prefab.GetComponentsInChildren<Rigidbody2D>(true).Length);

            BoxCollider2D[] walls = prefab.GetComponentsInChildren<BoxCollider2D>(true);
            Assert.AreEqual(4, walls.Length);

            int arenaLayer = LayerMask.NameToLayer(ArenaBounds.ArenaBoundsLayerName);
            for (int i = 0; i < walls.Length; i++)
            {
                Assert.IsFalse(walls[i].isTrigger);
                Assert.AreSame(material, walls[i].sharedMaterial);
                if (arenaLayer >= 0)
                {
                    Assert.AreEqual(arenaLayer, walls[i].gameObject.layer);
                }
            }

            Assert.AreEqual(-24f, bounds.LeftWall.transform.localPosition.x + (bounds.LeftWall.size.x * 0.5f), 0.0001f);
            Assert.AreEqual(24f, bounds.RightWall.transform.localPosition.x - (bounds.RightWall.size.x * 0.5f), 0.0001f);
            Assert.AreEqual(16f, bounds.TopWall.transform.localPosition.y - (bounds.TopWall.size.y * 0.5f), 0.0001f);
            Assert.AreEqual(-16f, bounds.BottomWall.transform.localPosition.y + (bounds.BottomWall.size.y * 0.5f), 0.0001f);
        }
#endif

        /// <summary>
        /// AC-3: Verifies <see cref="PlayerMovement.StepPhysics"/> clamps delta time spikes
        /// (<c>0.25s</c> -> <c>0.05s</c>), configures continuous zero-gravity/zero-friction
        /// <see cref="Rigidbody2D"/> settings, and updates <see cref="Rigidbody2D.linearVelocity"/>
        /// with zero managed heap allocations.
        /// </summary>
        [UnityTest]
        public IEnumerator StepPhysics_DeltaTimeSpike_ClampsToMaxDeltaTimeAndConfiguresRigidbody2D()
        {
            // Arrange
            PlayerMovement movement = CreatePlayerMovement(out FakePlayerInputReader fakeInput);
            yield return null;

            fakeInput.NextMoveInput = Vector2.right;
            movement.ApplyMoveInput(Vector2.right);

            // Warm up once before allocation check
            movement.StepPhysics(0.02f);

            // Act
            movement.StepPhysics(0.25f);

            // Assert dt clamp & physics settings
            Assert.AreEqual(0.05f, movement.LastClampedDeltaTime, 0.0001f);
            Assert.AreEqual(0.05f, PlayerMovement.ClampDeltaTime(0.25f), 0.0001f);
            Assert.AreEqual(0f, PlayerMovement.ClampDeltaTime(-0.1f), 0.0001f);
            Assert.AreEqual(0f, PlayerMovement.ClampDeltaTime(float.NaN), 0.0001f);

            Rigidbody2D body = movement.Body2D;
            CircleCollider2D collider = movement.BodyCollider;
            Assert.IsNotNull(body);
            Assert.IsNotNull(collider);
            Assert.AreEqual(CollisionDetectionMode2D.Continuous, body.collisionDetectionMode);
            Assert.AreEqual(RigidbodyConstraints2D.FreezeRotation, body.constraints);
            Assert.AreEqual(0f, body.gravityScale, 0.0001f);
            Assert.AreEqual(0f, body.linearDamping, 0.0001f);
            Assert.AreEqual(0f, body.angularDamping, 0.0001f);
            Assert.AreEqual(RigidbodyInterpolation2D.Interpolate, body.interpolation);
            Assert.AreEqual(PlayerMovement.DefaultPlayerColliderRadius, collider.radius, 0.0001f);
            Assert.IsNotNull(collider.sharedMaterial);
            Assert.AreEqual(0f, collider.sharedMaterial.friction, 0.0001f);
            Assert.AreEqual(0f, collider.sharedMaterial.bounciness, 0.0001f);
            Assert.AreEqual(movement.EffectiveMoveSpeed, body.linearVelocity.x, 0.0001f);
            Assert.AreEqual(0f, body.linearVelocity.y, 0.0001f);

            // Assert zero per-frame managed heap allocations
            Assert.That(() =>
            {
                movement.TickMovementInput();
                movement.StepPhysics(0.02f);
            }, Is.Not.AllocatingGCMemory());
        }

        /// <summary>
        /// AC-3: Verifies all scripts under <c>Assets/Scripts</c> contain zero legacy
        /// <c>Rigidbody2D.velocity</c> accesses (requiring Unity 6.6 <c>linearVelocity</c>).
        /// </summary>
        [Test]
        public void Codebase_AllRuntimeScripts_ContainZeroLegacyVelocityAccesses()
        {
            // Arrange
            string scriptsRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "Scripts"));
            Assert.IsTrue(Directory.Exists(scriptsRoot), $"Expected Scripts directory at {scriptsRoot}");

            string[] csFiles = Directory.GetFiles(scriptsRoot, "*.cs", SearchOption.AllDirectories);
            Assert.IsNotEmpty(csFiles);

            Regex blockCommentRegex = new Regex(@"/\*.*?\*/", RegexOptions.Singleline);
            Regex lineCommentRegex = new Regex(@"//.*?$", RegexOptions.Multiline);
            Regex legacyVelocityRegex = new Regex(@"\.\bvelocity\b", RegexOptions.Compiled);

            List<string> violations = new List<string>();

            // Act
            for (int i = 0; i < csFiles.Length; i++)
            {
                string source = File.ReadAllText(csFiles[i]);
                string withoutComments = blockCommentRegex.Replace(source, string.Empty);
                withoutComments = lineCommentRegex.Replace(withoutComments, string.Empty);

                if (legacyVelocityRegex.IsMatch(withoutComments))
                {
                    violations.Add(csFiles[i]);
                }
            }

            // Assert
            Assert.IsEmpty(
                violations,
                "Legacy Rigidbody2D.velocity usage is forbidden (use linearVelocity): " + string.Join(", ", violations));
        }

        private ArenaBounds CreateArenaBounds()
        {
            var arenaObject = new GameObject("TestArenaBounds");
            spawnedObjects.Add(arenaObject);
            return arenaObject.AddComponent<ArenaBounds>();
        }

        private PlayerMovement CreatePlayerMovement(out FakePlayerInputReader fakeInput)
        {
            var playerObject = new GameObject("TestPlayerMovement");
            spawnedObjects.Add(playerObject);
            var spriteRenderer = playerObject.AddComponent<SpriteRenderer>();
            PlayerMovement movement = playerObject.AddComponent<PlayerMovement>();
            fakeInput = new FakePlayerInputReader();
            movement.Configure(fakeInput, spriteRenderer);
            return movement;
        }

        private static void PlacePlayerAt(PlayerMovement movement, Vector2 position)
        {
            movement.transform.position = new Vector3(position.x, position.y, 0f);
            if (movement.Body2D != null)
            {
                movement.Body2D.position = position;
                movement.Body2D.linearVelocity = Vector2.zero;
            }

            Physics2D.SyncTransforms();
        }
    }
}
