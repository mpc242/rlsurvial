using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using LastSpark.Core.Lifecycle;
using LastSpark.Core.State;
using LastSpark.Foundation.Input;
using LastSpark.Foundation.Movement;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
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
    /// PlayMode verification suite for Story 2-3 (<c>TR-movement-003</c>, <c>ADR-0003</c>,
    /// <c>ADR-0004</c>, <c>ADR-0005</c>): sub-pixel smooth <c>16:9</c> camera follow and arena bounds
    /// clamping, centered <see cref="Camera.rect"/> safe-frame parity, <c>16 PPU</c> <c>Point</c>-filtered
    /// preview sprites, <see cref="PlayerMovement.LockMovement(bool)"/> input reset without disabling
    /// the <c>Gameplay</c> action map, <see cref="RunStateManager"/> precedence, and zero GC allocations.
    /// </summary>
    public sealed class PixelCameraAndLockTests
    {
        private readonly List<Object> spawnedObjects = new List<Object>();
        private readonly List<PlayerInputReader> createdReaders = new List<PlayerInputReader>();
        private Scene? loadedAdditiveScene;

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
            Time.timeScale = 1f;

            if (loadedAdditiveScene.HasValue && loadedAdditiveScene.Value.IsValid() && loadedAdditiveScene.Value.isLoaded)
            {
                AsyncOperation unloadOp = SceneManager.UnloadSceneAsync(loadedAdditiveScene.Value);
                if (unloadOp != null)
                {
                    while (!unloadOp.isDone)
                    {
                        yield return null;
                    }
                }

                loadedAdditiveScene = null;
            }

            for (int i = createdReaders.Count - 1; i >= 0; i--)
            {
                if (createdReaders[i] != null)
                {
                    createdReaders[i].Shutdown();
                }
            }

            createdReaders.Clear();

            for (int i = spawnedObjects.Count - 1; i >= 0; i--)
            {
                if (spawnedObjects[i] != null)
                {
                    Object.Destroy(spawnedObjects[i]);
                }
            }

            spawnedObjects.Clear();
            Time.timeScale = 1f;
            yield return null;
        }

        /// <summary>
        /// AC-1: Verifies <see cref="PixelCameraFollow.StepCameraFollow(float)"/> follows using
        /// <c>1 - exp(-k * dt)</c>, clamps spiked <c>dt = 0.25s</c> to <c>0.05s</c>, guards non-finite
        /// inputs, and clamps strictly to <c>[-9.0, +9.0] x [-7.5625, +7.5625]</c> at both corners
        /// <c>(+23, +15)</c> and <c>(-23, -15)</c>.
        /// </summary>
        [UnityTest]
        public IEnumerator StepCameraFollow_CornersAndSpikedDeltaTime_FollowsWithExpLerpAndClampsStrictly()
        {
            // Arrange
            ArenaBounds arena = CreateArenaBounds();
            var targetGo = new GameObject("FollowTarget");
            spawnedObjects.Add(targetGo);
            PixelCameraFollow follow = CreatePixelCameraFollow(targetGo.transform, arena);
            yield return null;

            // Act 1: Single spiked step dt = 0.25s -> clamped to 0.05s toward (+23, +15)
            targetGo.transform.position = new Vector3(23f, 15f, 0f);
            follow.transform.position = new Vector3(0f, 0f, PixelCameraFollow.DefaultCameraZ);
            follow.StepCameraFollow(0.25f);

            float expectedAlpha = 1f - Mathf.Exp(-PixelCameraFollow.DefaultFollowSmooth * PixelCameraFollow.MaxDeltaTime);
            Vector2 expectedFirstStep = Vector2.Lerp(Vector2.zero, new Vector2(23f, 15f), expectedAlpha);
            expectedFirstStep.x = Mathf.Clamp(expectedFirstStep.x, -9.0f, 9.0f);
            expectedFirstStep.y = Mathf.Clamp(expectedFirstStep.y, -7.5625f, 7.5625f);

            // Assert 1: Exponential damping with dt clamped at 0.05s
            Assert.AreEqual(expectedFirstStep.x, follow.transform.position.x, 0.0005f);
            Assert.AreEqual(expectedFirstStep.y, follow.transform.position.y, 0.0005f);
            Assert.AreEqual(PixelCameraFollow.DefaultCameraZ, follow.transform.position.z, 0.0001f);

            // Act 2: NaN / negative dt safety
            Vector3 beforeInvalidStep = follow.transform.position;
            follow.StepCameraFollow(float.NaN);
            follow.StepCameraFollow(float.PositiveInfinity);
            follow.StepCameraFollow(-0.5f);
            Assert.AreEqual(beforeInvalidStep.x, follow.transform.position.x, 0.0001f);
            Assert.AreEqual(beforeInvalidStep.y, follow.transform.position.y, 0.0001f);

            // Act 3: Converge under normal dt = 0.016f at (+23, +15)
            for (int i = 0; i < 120; i++)
            {
                follow.StepCameraFollow(0.016f);
            }

            // Assert 3: Clamped strictly at (+9.0, +7.5625)
            Assert.AreEqual(9.0f, follow.transform.position.x, 0.0001f);
            Assert.AreEqual(7.5625f, follow.transform.position.y, 0.0001f);
            Assert.AreEqual(9.0f, follow.ClampedPosition.x, 0.0001f);
            Assert.AreEqual(7.5625f, follow.ClampedPosition.y, 0.0001f);

            // Act 4: Move to opposite corner (-23, -15) and converge
            targetGo.transform.position = new Vector3(-23f, -15f, 0f);
            for (int i = 0; i < 200; i++)
            {
                follow.StepCameraFollow(0.016f);
            }

            // Assert 4: Clamped strictly at (-9.0, -7.5625)
            Assert.AreEqual(-9.0f, follow.transform.position.x, 0.0001f);
            Assert.AreEqual(-7.5625f, follow.transform.position.y, 0.0001f);
        }

        /// <summary>
        /// AC-1 (Post-Clamp Surge Offset): Verifies <see cref="PixelCameraFollow.SetVisualPulseOffset"/>
        /// applies a visual offset strictly post-clamp without drifting or corrupting <see cref="PixelCameraFollow.ClampedPosition"/>.
        /// </summary>
        [UnityTest]
        public IEnumerator SetVisualPulseOffset_AtCornerClamp_AppliesPostClampWithoutCorruptingClampedCenter()
        {
            // Arrange
            ArenaBounds arena = CreateArenaBounds();
            var targetGo = new GameObject("PulseTarget");
            spawnedObjects.Add(targetGo);
            targetGo.transform.position = new Vector3(23f, 15f, 0f);

            PixelCameraFollow follow = CreatePixelCameraFollow(targetGo.transform, arena);
            follow.SnapToTarget();
            yield return null;

            Assert.AreEqual(9.0f, follow.ClampedPosition.x, 0.0001f);
            Assert.AreEqual(7.5625f, follow.ClampedPosition.y, 0.0001f);

            // Act
            Vector2 pulse = new Vector2(0.08f, -0.05f);
            follow.SetVisualPulseOffset(pulse);
            follow.StepCameraFollow(0.016f);

            // Assert while pulse active
            Assert.AreEqual(9.0f, follow.ClampedPosition.x, 0.0001f);
            Assert.AreEqual(7.5625f, follow.ClampedPosition.y, 0.0001f);
            Assert.AreEqual(9.08f, follow.transform.position.x, 0.0001f);
            Assert.AreEqual(7.5125f, follow.transform.position.y, 0.0001f);

            // Act: clear pulse
            follow.SetVisualPulseOffset(Vector2.zero);

            // Assert clean return
            Assert.AreEqual(9.0f, follow.transform.position.x, 0.0001f);
            Assert.AreEqual(7.5625f, follow.transform.position.y, 0.0001f);
        }

        /// <summary>
        /// AC-2: Verifies orthographic camera configuration (<c>orthographicSize == 8.4375f</c>,
        /// <c>#0B0A12</c> background) and <see cref="PixelCameraFollow.UpdateViewportRect(int, int)"/>
        /// parity across <c>1280x720</c>, <c>1920x1080</c>, ultrawide pillarbox (<c>1920x900</c>),
        /// and tall letterbox (<c>1280x900</c>).
        /// </summary>
        [UnityTest]
        public IEnumerator CameraConfiguration_And_UpdateViewportRect_MaintainsExact16By9SafeFrame()
        {
            // Arrange
            var targetGo = new GameObject("ViewportTarget");
            spawnedObjects.Add(targetGo);
            PixelCameraFollow follow = CreatePixelCameraFollow(targetGo.transform, null);
            yield return null;

            Camera cam = follow.TargetCamera;
            Assert.IsNotNull(cam);
            Assert.IsTrue(cam.orthographic);
            Assert.AreEqual(8.4375f, cam.orthographicSize, 0.0001f);
            Assert.AreEqual(CameraClearFlags.SolidColor, cam.clearFlags);
            Assert.AreEqual(11f / 255f, cam.backgroundColor.r, 0.002f);
            Assert.AreEqual(10f / 255f, cam.backgroundColor.g, 0.002f);
            Assert.AreEqual(18f / 255f, cam.backgroundColor.b, 0.002f);

            // Act & Assert 16:9 (1280x720)
            Rect rect720 = follow.UpdateViewportRect(1280, 720);
            Assert.AreEqual(0f, rect720.x, 0.0001f);
            Assert.AreEqual(0f, rect720.y, 0.0001f);
            Assert.AreEqual(1f, rect720.width, 0.0001f);
            Assert.AreEqual(1f, rect720.height, 0.0001f);
            Assert.AreEqual(rect720, cam.rect);

            // Act & Assert 16:9 (1920x1080)
            Rect rect1080 = follow.UpdateViewportRect(1920, 1080);
            Assert.AreEqual(0f, rect1080.x, 0.0001f);
            Assert.AreEqual(0f, rect1080.y, 0.0001f);
            Assert.AreEqual(1f, rect1080.width, 0.0001f);
            Assert.AreEqual(1f, rect1080.height, 0.0001f);

            // Act & Assert Wider -> Pillarbox (1920x900)
            Rect rectPillarbox = follow.UpdateViewportRect(1920, 900);
            Assert.Greater(rectPillarbox.x, 0f);
            Assert.AreEqual(0f, rectPillarbox.y, 0.0001f);
            Assert.Less(rectPillarbox.width, 1f);
            Assert.AreEqual(1f, rectPillarbox.height, 0.0001f);
            Assert.AreEqual(0.5f, rectPillarbox.x + (rectPillarbox.width * 0.5f), 0.0001f);
            Assert.AreEqual(16f / 9f, (rectPillarbox.width * 1920f) / (rectPillarbox.height * 900f), 0.001f);

            // Act & Assert Narrower -> Letterbox (1280x900)
            Rect rectLetterbox = follow.UpdateViewportRect(1280, 900);
            Assert.AreEqual(0f, rectLetterbox.x, 0.0001f);
            Assert.Greater(rectLetterbox.y, 0f);
            Assert.AreEqual(1f, rectLetterbox.width, 0.0001f);
            Assert.Less(rectLetterbox.height, 1f);
            Assert.AreEqual(0.5f, rectLetterbox.y + (rectLetterbox.height * 0.5f), 0.0001f);
            Assert.AreEqual(16f / 9f, (rectLetterbox.width * 1280f) / (rectLetterbox.height * 900f), 0.001f);
        }

#if UNITY_EDITOR
        /// <summary>
        /// AC-2 (Editor Asset &amp; Scene Verification): Verifies built preview sprites under
        /// <c>Assets/Art/Preview/</c> import at <c>16 PPU</c> with <see cref="FilterMode.Point"/> and
        /// uncompressed settings, and verifies <c>Assets/Scenes/SampleScene.unity</c> loads cleanly with
        /// <see cref="PixelCameraFollow"/>, <see cref="ArenaBounds"/>, collider-free decor, and <see cref="RunStateManager"/>.
        /// </summary>
        [UnityTest]
        public IEnumerator BuiltPreviewSprites_ImportAt16PpuAndPointFilter_AndSampleSceneLoadsCleanly()
        {
            string[] spritePaths =
            {
                "Assets/Art/Preview/LanternBearer.png",
                "Assets/Art/Preview/GraveyardFloorTile.png",
                "Assets/Art/Preview/FencePost.png",
                "Assets/Art/Preview/TombstoneDecor.png"
            };

            for (int i = 0; i < spritePaths.Length; i++)
            {
                string path = spritePaths[i];
                Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                Assert.IsNotNull(sprite, $"Expected built preview sprite at '{path}'.");
                Assert.AreEqual(16f, sprite.pixelsPerUnit, 0.0001f, $"Expected 16 PPU on '{path}'.");
                Assert.IsNotNull(sprite.texture);
                Assert.AreEqual(FilterMode.Point, sprite.texture.filterMode, $"Expected Point filter on '{path}'.");

                TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
                Assert.IsNotNull(importer, $"Expected TextureImporter at '{path}'.");
                Assert.AreEqual(TextureImporterType.Sprite, importer.textureType);
                Assert.AreEqual(16f, importer.spritePixelsPerUnit, 0.0001f);
                Assert.AreEqual(FilterMode.Point, importer.filterMode);
                Assert.AreEqual(TextureImporterCompression.Uncompressed, importer.textureCompression);
                Assert.IsFalse(importer.mipmapEnabled);
            }

            AsyncOperation loadOp = SceneManager.LoadSceneAsync("SampleScene", LoadSceneMode.Additive);
            Assert.IsNotNull(loadOp, "Expected SampleScene to be enabled in EditorBuildSettings.");
            while (!loadOp.isDone)
            {
                yield return null;
            }

            Scene sampleScene = SceneManager.GetSceneByName("SampleScene");
            loadedAdditiveScene = sampleScene;
            Assert.IsTrue(sampleScene.IsValid() && sampleScene.isLoaded);

            PixelCameraFollow sceneCamera = Object.FindAnyObjectByType<PixelCameraFollow>();
            ArenaBounds sceneArena = Object.FindAnyObjectByType<ArenaBounds>();
            PlayerMovement scenePlayer = Object.FindAnyObjectByType<PlayerMovement>();
            RunStateManager sceneState = Object.FindAnyObjectByType<RunStateManager>();
            RunLifecycleController sceneLifecycle = Object.FindAnyObjectByType<RunLifecycleController>();

            Assert.IsNotNull(sceneCamera);
            Assert.IsNotNull(sceneArena);
            Assert.IsNotNull(scenePlayer);
            Assert.IsNotNull(sceneState);
            Assert.IsNotNull(sceneLifecycle);
            Assert.AreSame(scenePlayer.transform, sceneCamera.FollowTarget);
            Assert.AreEqual(8.4375f, sceneCamera.TargetCamera.orthographicSize, 0.0001f);
            Assert.AreEqual(11f / 255f, sceneCamera.TargetCamera.backgroundColor.r, 0.002f);
            Assert.AreEqual(10f / 255f, sceneCamera.TargetCamera.backgroundColor.g, 0.002f);
            Assert.AreEqual(18f / 255f, sceneCamera.TargetCamera.backgroundColor.b, 0.002f);

            Light2D[] sceneLights = Object.FindObjectsByType<Light2D>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            int pointLights = 0;
            int globalLights = 0;
            for (int i = 0; i < sceneLights.Length; i++)
            {
                if (sceneLights[i].gameObject.scene != sampleScene)
                {
                    continue;
                }

                if (sceneLights[i].lightType == Light2D.LightType.Point)
                {
                    pointLights++;
                }
                else if (sceneLights[i].lightType == Light2D.LightType.Global)
                {
                    globalLights++;
                }
            }

            Assert.AreEqual(1, pointLights, "ADR-0004 allows exactly 1 Point Light2D on Player.");
            Assert.AreEqual(1, globalLights, "ADR-0004 pairs the Point Light2D with 1 Global Light2D ambient floor.");

            GameObject[] rootObjects = sampleScene.GetRootGameObjects();
            GameObject decorRoot = null;
            for (int i = 0; i < rootObjects.Length; i++)
            {
                if (rootObjects[i].name == "EnvironmentDecor")
                {
                    decorRoot = rootObjects[i];
                    break;
                }
            }

            Assert.IsNotNull(decorRoot, "Expected EnvironmentDecor root in SampleScene.");
            Assert.AreEqual(0, decorRoot.GetComponentsInChildren<Collider2D>(true).Length,
                "EnvironmentDecor must have zero colliders per ADR-0001.");
            Assert.AreEqual(0, decorRoot.GetComponentsInChildren<Rigidbody2D>(true).Length,
                "EnvironmentDecor must have zero rigidbodies per ADR-0001.");
        }
#endif

        /// <summary>
        /// AC-3: Verifies holding <c>W</c> at <c>5.5</c> u/s, locking via <see cref="RunStateManager.RequestDraftPause"/>
        /// (<see cref="PlayerMovement.LockMovement(bool)"/>), releasing <c>W</c>, and resuming via
        /// <see cref="RunStateManager.NotifyDraftFinished"/> zeroes <see cref="Rigidbody2D.linearVelocity"/> on lock,
        /// prevents movement while locked, resumes with <c>(0, 0)</c> velocity (zero drift), and immediately
        /// reflects held <c>D</c> on unlock.
        /// </summary>
        [UnityTest]
        public IEnumerator LockMovement_HoldingWThenReleasingDuringDraftPause_ZerosVelocityAndResumesWithoutDrift()
        {
            // Arrange
            PlayerMovement movement = CreatePlayerMovement(out FakePlayerInputReader fakeInput);
            RunStateManager stateManager = CreateRunStateManager(movement, null);
            stateManager.StartPlaying();
            yield return null;

            // Hold W at 5.5 u/s
            fakeInput.NextMoveInput = Vector2.up;
            movement.TickMovementInput();
            movement.StepPhysics(0.02f);
            Assert.AreEqual(0f, movement.Body2D.linearVelocity.x, 0.0001f);
            Assert.AreEqual(5.5f, movement.Body2D.linearVelocity.y, 0.0001f);

            // Act 1: RequestDraftPause -> LockMovement(true), timeScale = 0
            stateManager.RequestDraftPause();
            Assert.AreEqual(RunPhase.Drafting, stateManager.CurrentPhase);
            Assert.IsFalse(stateManager.IsPlaying);
            Assert.AreEqual(0f, Time.timeScale, 0.0001f);
            Assert.IsTrue(movement.IsMovementLocked);
            Assert.AreEqual(Vector2.zero, movement.CurrentMoveDirection);
            Assert.AreEqual(Vector2.zero, movement.Body2D.linearVelocity);

            // Attempt movement inputs while locked
            movement.ApplyMoveInput(Vector2.right);
            movement.TickMovementInput();
            movement.StepPhysics(0.02f);
            Assert.AreEqual(Vector2.zero, movement.CurrentMoveDirection);
            Assert.AreEqual(Vector2.zero, movement.Body2D.linearVelocity);

            // Release W during draft pause, then finish draft
            fakeInput.NextMoveInput = Vector2.zero;
            stateManager.NotifyDraftFinished();

            // Assert 1: Resumes cleanly at (0, 0) with zero stuck drift
            Assert.AreEqual(RunPhase.Playing, stateManager.CurrentPhase);
            Assert.IsTrue(stateManager.IsPlaying);
            Assert.AreEqual(1f, Time.timeScale, 0.0001f);
            Assert.IsFalse(movement.IsMovementLocked);
            Assert.AreEqual(Vector2.zero, movement.CurrentMoveDirection);
            Assert.AreEqual(Vector2.zero, movement.Body2D.linearVelocity);

            // Act 2: Hold D while locked, then unlock directly -> immediate (5.5, 0) velocity
            movement.LockMovement(true);
            fakeInput.NextMoveInput = Vector2.right;
            movement.LockMovement(false);

            // Assert 2
            Assert.IsFalse(movement.IsMovementLocked);
            Assert.AreEqual(5.5f, movement.Body2D.linearVelocity.x, 0.0001f);
            Assert.AreEqual(0f, movement.Body2D.linearVelocity.y, 0.0001f);
        }

        /// <summary>
        /// AC-3 (ADR-0005): Verifies <see cref="PlayerInputReader"/> keeps the <c>Gameplay</c> action map
        /// enabled throughout <see cref="PlayerMovement.LockMovement(bool)"/> and <see cref="RunStateManager"/>
        /// Pause/Draft transitions while clearing cached input cleanly on lock.
        /// </summary>
        [UnityTest]
        public IEnumerator PlayerInputReader_LockMovementAndRunStateTransitions_KeepsGameplayMapEnabled()
        {
            // Arrange
            var go = new GameObject("RealInputPlayer");
            spawnedObjects.Add(go);
            PlayerInputReader reader = go.AddComponent<PlayerInputReader>();
            createdReaders.Add(reader);
            var sr = go.AddComponent<SpriteRenderer>();
            PlayerMovement movement = go.AddComponent<PlayerMovement>();
            movement.Configure(reader, sr);
            RunStateManager stateManager = CreateRunStateManager(movement, reader);
            yield return null;

            stateManager.StartPlaying();
            reader.ApplyRawMoveInput(Vector2.up);
            Assert.AreEqual(Vector2.up, reader.CurrentMoveInput);
            Assert.IsTrue(reader.IsGameplayMapEnabled);

            // Act 1: Draft pause
            stateManager.RequestDraftPause();

            // Assert 1: Gameplay remains enabled, cached move input cleared
            Assert.IsTrue(reader.IsGameplayMapEnabled);
            Assert.IsTrue(movement.IsMovementLocked);
            Assert.AreEqual(Vector2.zero, reader.CurrentMoveInput);
            Assert.AreEqual(Vector2.zero, movement.Body2D.linearVelocity);

            // Act 2: Finish draft -> TogglePause -> Resume
            stateManager.NotifyDraftFinished();
            Assert.IsTrue(reader.IsGameplayMapEnabled);
            Assert.IsFalse(movement.IsMovementLocked);

            stateManager.TogglePause();
            Assert.AreEqual(RunPhase.Paused, stateManager.CurrentPhase);
            Assert.IsTrue(reader.IsGameplayMapEnabled);
            Assert.IsTrue(movement.IsMovementLocked);

            stateManager.TogglePause();
            Assert.AreEqual(RunPhase.Playing, stateManager.CurrentPhase);
            Assert.IsTrue(reader.IsGameplayMapEnabled);
            Assert.IsFalse(movement.IsMovementLocked);
        }

        /// <summary>
        /// AC-3 (ADR-0003): Verifies <see cref="RunStateManager"/> enforces
        /// <c>EndRun &gt; Draft &gt; Pause &gt; Playing</c> precedence and restores
        /// <see cref="Time.timeScale"/> cleanly on shutdown.
        /// </summary>
        [UnityTest]
        public IEnumerator RunStateManager_ModalPrecedence_EnforcesEndRunOverDraftOverPause()
        {
            // Arrange
            PlayerMovement movement = CreatePlayerMovement(out FakePlayerInputReader _);
            RunStateManager stateManager = CreateRunStateManager(movement, null);
            yield return null;

            // Title ignores TogglePause
            stateManager.EnterTitle();
            Assert.AreEqual(RunPhase.Title, stateManager.CurrentPhase);
            stateManager.TogglePause();
            Assert.AreEqual(RunPhase.Title, stateManager.CurrentPhase);

            // Playing -> Paused -> Playing
            stateManager.StartPlaying();
            Assert.IsTrue(stateManager.IsPlaying);
            stateManager.TogglePause();
            Assert.AreEqual(RunPhase.Paused, stateManager.CurrentPhase);
            Assert.AreEqual(0f, Time.timeScale, 0.0001f);
            stateManager.TogglePause();
            Assert.AreEqual(RunPhase.Playing, stateManager.CurrentPhase);
            Assert.AreEqual(1f, Time.timeScale, 0.0001f);

            // Drafting ignores TogglePause, Defeat preempts Drafting
            stateManager.RequestDraftPause();
            Assert.AreEqual(RunPhase.Drafting, stateManager.CurrentPhase);
            stateManager.TogglePause();
            Assert.AreEqual(RunPhase.Drafting, stateManager.CurrentPhase);

            stateManager.TriggerDefeat();
            Assert.AreEqual(RunPhase.Defeat, stateManager.CurrentPhase);
            Assert.IsFalse(stateManager.IsPlaying);
            Assert.AreEqual(0f, Time.timeScale, 0.0001f);
            Assert.IsTrue(movement.IsMovementLocked);

            // NotifyDraftFinished, TogglePause, and RequestDraftPause are all ignored after Defeat
            stateManager.NotifyDraftFinished();
            stateManager.TogglePause();
            stateManager.RequestDraftPause();
            Assert.AreEqual(RunPhase.Defeat, stateManager.CurrentPhase);
            Assert.AreEqual(0f, Time.timeScale, 0.0001f);

            // Victory preempts Paused and blocks RequestDraftPause / TogglePause
            stateManager.StartPlaying();
            stateManager.TogglePause();
            Assert.AreEqual(RunPhase.Paused, stateManager.CurrentPhase);
            stateManager.TriggerVictory();
            Assert.AreEqual(RunPhase.Victory, stateManager.CurrentPhase);
            Assert.AreEqual(0f, Time.timeScale, 0.0001f);
            Assert.IsTrue(movement.IsMovementLocked);
            stateManager.RequestDraftPause();
            stateManager.TogglePause();
            Assert.AreEqual(RunPhase.Victory, stateManager.CurrentPhase);

            // Shutdown restores Time.timeScale = 1f
            stateManager.RestoreTimeScaleOnShutdown();
            Assert.AreEqual(1f, Time.timeScale, 0.0001f);

            // Default Awake Title phase locks movement, zeroes timeScale, and ignores RequestDraftPause
            var defaultGo = new GameObject("DefaultTitleRunStateManager");
            spawnedObjects.Add(defaultGo);
            defaultGo.SetActive(false);
            RunStateManager defaultState = defaultGo.AddComponent<RunStateManager>();
            defaultState.Configure(movement, null);
            defaultGo.SetActive(true);
            Assert.AreEqual(RunPhase.Title, defaultState.CurrentPhase);
            Assert.IsFalse(defaultState.IsPlaying);
            Assert.AreEqual(0f, Time.timeScale, 0.0001f);
            Assert.IsTrue(movement.IsMovementLocked);
            defaultState.RequestDraftPause();
            Assert.AreEqual(RunPhase.Title, defaultState.CurrentPhase);
            defaultState.RestoreTimeScaleOnShutdown();
        }

        /// <summary>
        /// AC-1 &amp; AC-3 (Performance Guardrail): Verifies <see cref="PixelCameraFollow.StepCameraFollow"/>,
        /// <see cref="PixelCameraFollow.UpdateViewportRect"/>, and <see cref="PlayerMovement.LockMovement"/>
        /// execute with zero managed heap allocations.
        /// </summary>
        [UnityTest]
        public IEnumerator CameraAndLockHotPaths_ExecuteWithZeroGcAllocations()
        {
            // Arrange
            ArenaBounds arena = CreateArenaBounds();
            PlayerMovement movement = CreatePlayerMovement(out FakePlayerInputReader fakeInput);
            PixelCameraFollow follow = CreatePixelCameraFollow(movement.transform, arena);
            yield return null;

            // Warm up once before measurement
            fakeInput.NextMoveInput = Vector2.up;
            follow.StepCameraFollow(0.016f);
            follow.UpdateViewportRect(1280, 720);
            movement.LockMovement(true);
            movement.LockMovement(false);

            // Assert
            Assert.That(() =>
            {
                follow.StepCameraFollow(0.016f);
                follow.UpdateViewportRect(1920, 900);
                movement.LockMovement(true);
                movement.LockMovement(false);
            }, Is.Not.AllocatingGCMemory());
        }

        /// <summary>
        /// AC-1 &amp; AC-2 (ADR-0004): Verifies runtime scripts under <c>Assets/Scripts</c> never reference
        /// <c>Cinemachine</c> or <c>PixelPerfectCamera</c>.
        /// </summary>
        [Test]
        public void Codebase_AllRuntimeScripts_ContainZeroCinemachineOrPixelPerfectCamera()
        {
            string scriptsRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "Scripts"));
            Assert.IsTrue(Directory.Exists(scriptsRoot), $"Expected Scripts directory at {scriptsRoot}");

            string[] csFiles = Directory.GetFiles(scriptsRoot, "*.cs", SearchOption.AllDirectories);
            Assert.IsNotEmpty(csFiles);

            Regex blockCommentRegex = new Regex(@"/\*.*?\*/", RegexOptions.Singleline);
            Regex lineCommentRegex = new Regex(@"//.*?$", RegexOptions.Multiline);
            Regex forbiddenRegex = new Regex(@"\b(Cinemachine|PixelPerfectCamera)\b", RegexOptions.Compiled);

            var violations = new List<string>();
            for (int i = 0; i < csFiles.Length; i++)
            {
                string source = File.ReadAllText(csFiles[i]);
                string withoutComments = blockCommentRegex.Replace(source, string.Empty);
                withoutComments = lineCommentRegex.Replace(withoutComments, string.Empty);

                if (forbiddenRegex.IsMatch(withoutComments))
                {
                    violations.Add(csFiles[i]);
                }
            }

            Assert.IsEmpty(
                violations,
                "Cinemachine and PixelPerfectCamera are forbidden per ADR-0004: " + string.Join(", ", violations));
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

        private PixelCameraFollow CreatePixelCameraFollow(Transform target, ArenaBounds arena)
        {
            var cameraObject = new GameObject("TestPixelCamera");
            spawnedObjects.Add(cameraObject);
            cameraObject.transform.position = new Vector3(0f, 0f, PixelCameraFollow.DefaultCameraZ);
            Camera cam = cameraObject.AddComponent<Camera>();
            PixelCameraFollow follow = cameraObject.AddComponent<PixelCameraFollow>();
            follow.Configure(target, cam, arena);
            return follow;
        }

        private RunStateManager CreateRunStateManager(PlayerMovement movement, PlayerInputReader reader)
        {
            var stateObject = new GameObject("TestRunStateManager");
            spawnedObjects.Add(stateObject);
            RunStateManager stateManager = stateObject.AddComponent<RunStateManager>();
            stateManager.Configure(movement, reader);
            return stateManager;
        }
    }
}
