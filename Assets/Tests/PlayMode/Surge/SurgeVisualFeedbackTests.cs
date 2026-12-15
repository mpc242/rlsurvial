using System.Collections;
using System.Collections.Generic;
using LastSpark.Core.Health;
using LastSpark.Core.Lifecycle;
using LastSpark.Core.Simulation;
using LastSpark.Core.State;
using LastSpark.Feature.Surge;
using LastSpark.Foundation.Events;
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

namespace Game.Tests.PlayMode.Surge
{
    /// <summary>
    /// PlayMode verification suite for Story 5-3 (<c>TR-surge-003</c>, <c>ADR-0004</c>):
    /// <c>TC-5-3-01..03</c> verifying single player <see cref="Light2D"/> <c>#FFB347 -&gt; #E63946</c> shift
    /// with zero spawned <see cref="Light2D"/> components (<c>&lt;= 2</c> total lights scene-wide),
    /// crisp <c>16 PPU</c> <c>Point</c>-filtered rotating sawtooth ring (<c>1.5s</c> w/ rapid blink in
    /// <c>[1.1s..1.5s]</c>), <c>0.04s</c> post-clamp camera pulse (<c>&lt;= 0.1f</c>),
    /// <see cref="LastBreathSurgeController.TotalClutchesCount"/> increment &amp; <c>ResetRun()</c> reset,
    /// <c>Time.timeScale = 0</c> freeze, <c>SampleScene.unity</c> showcase wiring, and <c>0 B/frame</c> GC.
    /// </summary>
    public sealed class SurgeVisualFeedbackTests
    {
        private readonly List<Object> spawnedObjects = new List<Object>();
        private Scene? loadedAdditiveScene;

        [SetUp]
        public void SetUp()
        {
            GameEventBus.ResetStaticState();
            Time.timeScale = 1f;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            GameEventBus.ResetStaticState();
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

            for (int i = spawnedObjects.Count - 1; i >= 0; i--)
            {
                Object target = spawnedObjects[i];
                if (target != null)
                {
                    Object.Destroy(target);
                }
            }

            spawnedObjects.Clear();
            yield return null;
        }

        /// <summary>
        /// TC-5-3-01: Verifies Surge activation shifts the existing player <see cref="Light2D"/>
        /// cleanly from <c>#FFB347</c> to <c>#E63946</c> without spawning any additional <see cref="Light2D"/>
        /// (<c>&lt;= 2</c> active lights scene-wide), holds <c>#E63946</c> through <c>5.0s</c> Overload,
        /// and restores <c>#FFB347</c> on expiry, death (<c>Locked</c>), and <c>ResetRun()</c>.
        /// </summary>
        [UnityTest]
        public IEnumerator SurgeLightShift_ReadyToActiveToExpiryDeathAndReset_ShiftsInPlaceWithZeroSpawnedLights()
        {
            // Arrange
            CreateVisualHarness(
                maxHp: 100,
                initialHp: 35,
                out HealthDamageService health,
                out SimulationCoordinator coordinator,
                out RunLifecycleController lifecycle,
                out _,
                out LastBreathSurgeController surge,
                out SurgeVisualFeedback visualFeedback,
                out Light2D playerLight,
                out Light2D _,
                out SpriteRenderer _,
                out PixelCameraFollow _);

            yield return null;

            AssertColorApprox(SurgeVisualFeedback.DefaultEmberLightColor, playerLight.color);
            Assert.AreEqual(2, CountLightsInActiveScene());
            Assert.IsFalse(visualFeedback.IsSurgeVisualActive);

            // Act 1: 25 dmg drops HP 35 -> 10 (< 30%) -> triggers Surge
            Assert.IsTrue(health.ApplyPlayerHit(25, isTelegraphedBossHit: false));
            Assert.AreEqual(SurgeState.Active, surge.CurrentState);
            Assert.IsTrue(visualFeedback.IsSurgeVisualActive);
            AssertColorApprox(SurgeVisualFeedback.DefaultInfernoLightColor, playerLight.color);
            Assert.AreEqual(2, CountLightsInActiveScene(), "Must spawn zero additional Light2D components.");

            // Act 2: Step past 1.5s shield into unshielded Overload (t = 2.0s) -> Light2D stays #E63946
            StepSimulationDuration(coordinator, 2.00f);
            Assert.AreEqual(SurgeState.Active, surge.CurrentState);
            Assert.IsFalse(visualFeedback.IsShieldRingActive);
            AssertColorApprox(SurgeVisualFeedback.DefaultInfernoLightColor, playerLight.color);

            // Act 3: Complete remaining 3.0s Overload -> transitions to Cooldown -> restores #FFB347
            StepSimulationDuration(coordinator, 3.00f);
            Assert.AreEqual(SurgeState.Cooldown, surge.CurrentState);
            Assert.IsFalse(visualFeedback.IsSurgeVisualActive);
            AssertColorApprox(SurgeVisualFeedback.DefaultEmberLightColor, playerLight.color);

            // Act 4: Complete 25.0s Cooldown, trigger Surge 2, then kill player -> Locked restores #FFB347
            StepSimulationDuration(coordinator, 25.00f);
            Assert.AreEqual(SurgeState.Ready, surge.CurrentState);

            health.ApplyHeal(10, allowAboveLowHpThreshold: false); // 20/100 (< 30%)
            Assert.IsFalse(health.ApplyPlayerHit(25, isTelegraphedBossHit: false));
            Assert.AreEqual(SurgeState.Active, surge.CurrentState);
            AssertColorApprox(SurgeVisualFeedback.DefaultInfernoLightColor, playerLight.color);

            StepSimulationDuration(coordinator, 1.55f); // Shield expires
            Assert.IsTrue(health.ApplyPlayerHit(25, isTelegraphedBossHit: false)); // Lethal 20 -> 0
            Assert.AreEqual(SurgeState.Locked, surge.CurrentState);
            AssertColorApprox(SurgeVisualFeedback.DefaultEmberLightColor, playerLight.color);

            // Act 5: ResetRun() keeps #FFB347 and zeroes TotalClutchesCount
            lifecycle.ResetRun();
            Assert.AreEqual(SurgeState.Ready, surge.CurrentState);
            Assert.AreEqual(0, surge.TotalClutchesCount);
            AssertColorApprox(SurgeVisualFeedback.DefaultEmberLightColor, playerLight.color);
            Assert.AreEqual(2, CountLightsInActiveScene());
        }

        /// <summary>
        /// TC-5-3-02: Verifies rotating sawtooth shield ring across <c>1.5s</c> (solid in <c>[0..1.1s)</c>,
        /// rapid blink ON/OFF in <c>[1.1s..1.5s]</c>, hidden at <c>1.5s</c>), <c>0.04s</c> post-clamp
        /// camera pulse <c>&lt;= 0.1f</c> at arena corner bounds, and <see cref="LastBreathSurgeController.TotalClutchesCount"/>
        /// increment &amp; <c>ResetRun()</c> reset.
        /// </summary>
        [UnityTest]
        public IEnumerator SawtoothRingAndCameraPulse_RotatesBlinksInFinal04SecondsPulsesPostClampAndTracksClutches()
        {
            // Arrange: Place player at arena corner (+23, +15) so camera clamps at (+9.0, +7.5625)
            CreateVisualHarness(
                maxHp: 100,
                initialHp: 20,
                out HealthDamageService health,
                out SimulationCoordinator coordinator,
                out RunLifecycleController lifecycle,
                out _,
                out LastBreathSurgeController surge,
                out SurgeVisualFeedback visualFeedback,
                out Light2D _,
                out Light2D _,
                out SpriteRenderer ringRenderer,
                out PixelCameraFollow cameraFollow);

            health.transform.position = new Vector3(23f, 15f, 0f);
            cameraFollow.SnapToTarget();
            yield return null;

            Assert.AreEqual(0, surge.TotalClutchesCount);
            Assert.IsFalse(visualFeedback.IsRingVisible);
            Assert.AreEqual(9.0f, cameraFollow.ClampedPosition.x, 0.001f);
            Assert.AreEqual(7.5625f, cameraFollow.ClampedPosition.y, 0.001f);

            // Act 1: Trigger Surge -> clutch count = 1, ring visible, 0.04s pulse active <= 0.1f post-clamp
            Assert.IsFalse(health.ApplyPlayerHit(25, isTelegraphedBossHit: false));
            Assert.AreEqual(1, surge.TotalClutchesCount);
            Assert.IsTrue(visualFeedback.IsShieldRingActive);
            Assert.IsTrue(visualFeedback.IsRingVisible);
            Assert.IsFalse(visualFeedback.IsShieldBlinkPhase);
            Assert.IsTrue(visualFeedback.IsPulseActive);
            Assert.Greater(cameraFollow.VisualPulseOffset.magnitude, 0.001f);
            Assert.LessOrEqual(cameraFollow.VisualPulseOffset.magnitude, PixelCameraFollow.MaxVisualPulseRadius + 0.0001f);
            Assert.AreEqual(9.0f, cameraFollow.ClampedPosition.x, 0.001f, "Pulse must apply post-clamp without mutating ClampedPosition.");
            Assert.AreEqual(7.5625f, cameraFollow.ClampedPosition.y, 0.001f);

            // Act 2: Single 0.05s step (> 0.04s pulse duration) clears camera pulse back to zero
            coordinator.StepSimulation(0.05f);
            Assert.IsFalse(visualFeedback.IsPulseActive);
            Assert.AreEqual(Vector2.zero, cameraFollow.VisualPulseOffset);
            Assert.Greater(visualFeedback.RingRotationDegrees, 0f, "Sawtooth ring must rotate smoothly.");

            // Act 3: Step to t = 1.05s (still solid, before 1.1s blink window)
            StepSimulationDuration(coordinator, 1.00f);
            Assert.IsTrue(visualFeedback.IsShieldRingActive);
            Assert.IsTrue(visualFeedback.IsRingVisible);
            Assert.IsFalse(visualFeedback.IsShieldBlinkPhase);

            // Act 4: Step through [1.10s..1.45s] -> IsShieldBlinkPhase true and observes both ON and OFF frames
            bool observedBlinkOn = false;
            bool observedBlinkOff = false;
            for (int i = 0; i < 8; i++)
            {
                coordinator.StepSimulation(0.05f);
                if (visualFeedback.IsShieldRingActive)
                {
                    Assert.IsTrue(visualFeedback.IsShieldBlinkPhase, $"Expected blink phase at step {i}.");
                    if (ringRenderer.enabled)
                    {
                        observedBlinkOn = true;
                    }
                    else
                    {
                        observedBlinkOff = true;
                    }
                }
            }

            Assert.IsTrue(observedBlinkOn, "Expected sawtooth ring ON frame during [1.1s..1.5s] blink.");
            Assert.IsTrue(observedBlinkOff, "Expected sawtooth ring OFF frame during [1.1s..1.5s] blink.");

            // Act 5: Finish 1.5s shield (t = 1.50s) -> ring disables while Surge Overload continues
            StepSimulationDuration(coordinator, 0.05f);
            Assert.IsFalse(visualFeedback.IsShieldRingActive);
            Assert.IsFalse(visualFeedback.IsRingVisible);
            Assert.IsTrue(visualFeedback.IsSurgeVisualActive);

            // Act 6: Finish Overload (3.5s) + Cooldown (25.0s) and trigger Surge 2 -> TotalClutchesCount == 2
            StepSimulationDuration(coordinator, 28.50f);
            Assert.AreEqual(SurgeState.Ready, surge.CurrentState);
            Assert.IsFalse(health.ApplyPlayerHit(25, isTelegraphedBossHit: false));
            Assert.AreEqual(2, surge.TotalClutchesCount);
            Assert.IsTrue(visualFeedback.IsRingVisible);

            // Act 7: ResetRun() clears ring, pulse, and TotalClutchesCount == 0
            lifecycle.ResetRun();
            Assert.AreEqual(0, surge.TotalClutchesCount);
            Assert.IsFalse(visualFeedback.IsShieldRingActive);
            Assert.IsFalse(visualFeedback.IsRingVisible);
            Assert.IsFalse(visualFeedback.IsPulseActive);
            Assert.AreEqual(Vector2.zero, cameraFollow.VisualPulseOffset);
        }

        /// <summary>
        /// Verifies <see cref="RunStateManager.RequestDraftPause"/> (<c>Time.timeScale = 0</c>)
        /// freezes <see cref="SurgeVisualFeedback"/> shield ring rotation, blink, and pulse timers.
        /// </summary>
        [UnityTest]
        public IEnumerator SurgeVisualFeedback_DraftPauseTimeScaleZero_FreezesRingAndPulseTimers()
        {
            // Arrange
            CreateVisualHarness(
                maxHp: 100,
                initialHp: 20,
                out HealthDamageService health,
                out SimulationCoordinator coordinator,
                out _,
                out RunStateManager stateManager,
                out _,
                out SurgeVisualFeedback visualFeedback,
                out _,
                out _,
                out _,
                out _);

            yield return null;

            Assert.IsFalse(health.ApplyPlayerHit(25, isTelegraphedBossHit: false));
            float initialRotation = visualFeedback.RingRotationDegrees;
            float initialShield = visualFeedback.ShieldVisualRemainingTimer;
            float initialPulse = visualFeedback.PulseRemainingTimer;

            // Act: Enter Drafting (Time.timeScale = 0f)
            stateManager.RequestDraftPause();
            yield return null;
            yield return null;
            visualFeedback.TickVisualFeedback(0.05f);
            coordinator.StepSimulation(0.05f);

            // Assert: Visual timers & rotation frozen while paused
            Assert.AreEqual(initialRotation, visualFeedback.RingRotationDegrees, 0.0001f);
            Assert.AreEqual(initialShield, visualFeedback.ShieldVisualRemainingTimer, 0.0001f);
            Assert.AreEqual(initialPulse, visualFeedback.PulseRemainingTimer, 0.0001f);
            Assert.IsTrue(visualFeedback.IsPulseActive);

            // Resume -> advances normally
            stateManager.NotifyDraftFinished();
            coordinator.StepSimulation(0.05f);
            Assert.Greater(visualFeedback.RingRotationDegrees, initialRotation);
            Assert.IsFalse(visualFeedback.IsPulseActive);
        }

        /// <summary>
        /// Performance Guardrail: Verifies <see cref="SurgeVisualFeedback.TickSurge"/> across solid shield,
        /// final <c>0.4s</c> blink, and pulse expiry allocates <c>0 B</c> heap memory per frame.
        /// </summary>
        [UnityTest]
        public IEnumerator TickVisualFeedback_SolidBlinkAndOverload_AllocatesZeroGcBytes()
        {
            // Arrange
            CreateVisualHarness(
                maxHp: 100,
                initialHp: 20,
                out HealthDamageService health,
                out SimulationCoordinator coordinator,
                out _,
                out _,
                out _,
                out SurgeVisualFeedback visualFeedback,
                out _,
                out _,
                out _,
                out _);

            yield return null;

            // Warm up in Ready
            coordinator.StepSimulation(0.05f);

            // Activate Surge and warm up pulse expiry step
            health.ApplyPlayerHit(25, isTelegraphedBossHit: false);
            coordinator.StepSimulation(0.02f);

            Assert.That(() =>
            {
                coordinator.StepSimulation(0.03f); // Expires 0.04s pulse cleanly
            }, Is.Not.AllocatingGCMemory());

            // Advance into [1.1s..1.5s] blink window and assert 0 B GC across blink toggles
            StepSimulationDuration(coordinator, 1.05f);
            Assert.IsTrue(visualFeedback.IsShieldBlinkPhase);

            Assert.That(() =>
            {
                coordinator.StepSimulation(0.05f);
                coordinator.StepSimulation(0.05f);
            }, Is.Not.AllocatingGCMemory());
        }

#if UNITY_EDITOR
        /// <summary>
        /// TC-5-3-01..03 (Asset &amp; Scene Verification): Verifies <c>Assets/Art/Vfx/SurgeSawtoothRing.png</c>
        /// imports at <c>16 PPU</c> with <see cref="FilterMode.Point"/> and uncompressed <c>#FFF3B0</c>/<c>#E63946</c>
        /// pixels, and verifies <c>Assets/Scenes/SampleScene.unity</c> loads with Surge showcase components
        /// while maintaining strictly <c>&lt;= 2</c> <see cref="Light2D"/> lights scene-wide.
        /// </summary>
        [UnityTest]
        public IEnumerator SurgeSawtoothSpriteAndSampleScene_ImportSettingsAndLightBudgetAreValid()
        {
            const string ringPath = "Assets/Art/Vfx/SurgeSawtoothRing.png";
            Sprite ringSprite = AssetDatabase.LoadAssetAtPath<Sprite>(ringPath);
            Assert.IsNotNull(ringSprite, $"Expected generated sawtooth ring sprite at '{ringPath}'.");
            Assert.AreEqual(16f, ringSprite.pixelsPerUnit, 0.0001f);
            Assert.IsNotNull(ringSprite.texture);
            Assert.AreEqual(FilterMode.Point, ringSprite.texture.filterMode);
            Assert.AreEqual(32, ringSprite.texture.width);
            Assert.AreEqual(32, ringSprite.texture.height);

            TextureImporter importer = AssetImporter.GetAtPath(ringPath) as TextureImporter;
            Assert.IsNotNull(importer);
            Assert.AreEqual(TextureImporterType.Sprite, importer.textureType);
            Assert.AreEqual(16f, importer.spritePixelsPerUnit, 0.0001f);
            Assert.AreEqual(FilterMode.Point, importer.filterMode);
            Assert.AreEqual(TextureImporterCompression.Uncompressed, importer.textureCompression);
            Assert.IsFalse(importer.mipmapEnabled);

            AsyncOperation loadOp = SceneManager.LoadSceneAsync("SampleScene", LoadSceneMode.Additive);
            Assert.IsNotNull(loadOp);
            while (!loadOp.isDone)
            {
                yield return null;
            }

            Scene sampleScene = SceneManager.GetSceneByName("SampleScene");
            loadedAdditiveScene = sampleScene;
            Assert.IsTrue(sampleScene.IsValid() && sampleScene.isLoaded);

            yield return null;

            LastBreathSurgeController sceneSurge = Object.FindAnyObjectByType<LastBreathSurgeController>();
            SurgeVisualFeedback sceneVisual = Object.FindAnyObjectByType<SurgeVisualFeedback>();
            SurgePreviewShowcase sceneShowcase = Object.FindAnyObjectByType<SurgePreviewShowcase>();

            Assert.IsNotNull(sceneSurge);
            Assert.IsNotNull(sceneVisual);
            Assert.IsNotNull(sceneShowcase);
            Assert.IsNotNull(sceneVisual.PlayerPointLight);
            Assert.IsNotNull(sceneVisual.SawtoothRingRenderer);
            Assert.AreSame(ringSprite, sceneVisual.SawtoothRingRenderer.sprite);
            Assert.IsTrue(sceneVisual.IsShowcasePreviewActive);
            Assert.IsTrue(sceneVisual.IsRingVisible);
            AssertColorApprox(SurgeVisualFeedback.DefaultInfernoLightColor, sceneVisual.PlayerPointLight.color);

            Light2D[] sceneLights = Object.FindObjectsByType<Light2D>(FindObjectsInactive.Include);
            int sampleSceneLights = 0;
            for (int i = 0; i < sceneLights.Length; i++)
            {
                if (sceneLights[i].gameObject.scene == sampleScene)
                {
                    sampleSceneLights++;
                }
            }

            Assert.LessOrEqual(sampleSceneLights, 2, "SampleScene must strictly respect <= 2 Light2D budget (1 Point + 1 Global).");
        }
#endif

        private int CountLightsInActiveScene()
        {
            Scene activeScene = gameObjectSceneFallback();
            Light2D[] lights = Object.FindObjectsByType<Light2D>(FindObjectsInactive.Exclude);
            int count = 0;
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i].gameObject.scene == activeScene)
                {
                    count++;
                }
            }

            return count;
        }

        private Scene gameObjectSceneFallback()
        {
            if (spawnedObjects.Count > 0 && spawnedObjects[0] is GameObject go)
            {
                return go.scene;
            }

            return SceneManager.GetActiveScene();
        }

        private static void StepSimulationDuration(SimulationCoordinator coordinator, float totalSeconds)
        {
            const float step = 0.05f;
            int steps = Mathf.RoundToInt(totalSeconds / step);
            for (int i = 0; i < steps; i++)
            {
                coordinator.StepSimulation(step);
            }
        }

        private static void AssertColorApprox(Color expected, Color actual)
        {
            Assert.AreEqual(expected.r, actual.r, 0.01f, "Light2D red channel mismatch.");
            Assert.AreEqual(expected.g, actual.g, 0.01f, "Light2D green channel mismatch.");
            Assert.AreEqual(expected.b, actual.b, 0.01f, "Light2D blue channel mismatch.");
        }

        private void CreateVisualHarness(
            int maxHp,
            int initialHp,
            out HealthDamageService health,
            out SimulationCoordinator coordinator,
            out RunLifecycleController lifecycle,
            out RunStateManager stateManager,
            out LastBreathSurgeController surge,
            out SurgeVisualFeedback visualFeedback,
            out Light2D playerLight,
            out Light2D globalLight,
            out SpriteRenderer ringRenderer,
            out PixelCameraFollow cameraFollow)
        {
            GameObject root = new GameObject("SurgeVisualTestHarness");
            spawnedObjects.Add(root);

            var globalLightGo = new GameObject("GlobalLight2D");
            globalLightGo.transform.SetParent(root.transform, false);
            globalLight = globalLightGo.AddComponent<Light2D>();
            globalLight.lightType = Light2D.LightType.Global;
            globalLight.intensity = 0.35f;

            var arenaGo = new GameObject("ArenaBounds");
            arenaGo.transform.SetParent(root.transform, false);
            ArenaBounds arenaBounds = arenaGo.AddComponent<ArenaBounds>();

            var playerGo = new GameObject("Player");
            playerGo.transform.SetParent(root.transform, false);

            PlayerMovement movement = playerGo.AddComponent<PlayerMovement>();
            stateManager = root.AddComponent<RunStateManager>();
            stateManager.Configure(movement, reader: null);
            stateManager.StartPlaying();

            coordinator = root.AddComponent<SimulationCoordinator>();
            coordinator.Configure(stateManager);

            lifecycle = root.AddComponent<RunLifecycleController>();
            lifecycle.Configure(targetPoolService: null);

            health = playerGo.AddComponent<HealthDamageService>();
            health.Configure(targetMaxHp: maxHp, initialHp: initialHp);

            coordinator.RegisterCombat(health);
            lifecycle.RegisterResettable(health);
            lifecycle.RegisterResettable(stateManager);

            var lanternGo = new GameObject("LanternLight2D");
            lanternGo.transform.SetParent(playerGo.transform, false);
            playerLight = lanternGo.AddComponent<Light2D>();
            playerLight.lightType = Light2D.LightType.Point;
            playerLight.color = SurgeVisualFeedback.DefaultEmberLightColor;
            playerLight.intensity = SurgeVisualFeedback.DefaultBaselineLightIntensity;

            var ringGo = new GameObject("SurgeSawtoothRing");
            ringGo.transform.SetParent(playerGo.transform, false);
            ringRenderer = ringGo.AddComponent<SpriteRenderer>();
            ringRenderer.enabled = false;

            var camGo = new GameObject("TestCamera");
            camGo.transform.SetParent(root.transform, false);
            Camera cam = camGo.AddComponent<Camera>();
            cameraFollow = camGo.AddComponent<PixelCameraFollow>();
            cameraFollow.Configure(playerGo.transform, cam, arenaBounds);

            SurgeConfigSO runtimeConfig = SurgeConfigSO.CreateRuntimeFallback();
            spawnedObjects.Add(runtimeConfig);

            surge = playerGo.AddComponent<LastBreathSurgeController>();
            surge.Configure(
                targetHealthService: health,
                targetPlayerMovement: movement,
                targetSimulationCoordinator: coordinator,
                targetLifecycleController: lifecycle,
                targetRunStateManager: stateManager,
                targetConfig: runtimeConfig);

            visualFeedback = playerGo.AddComponent<SurgeVisualFeedback>();
            visualFeedback.Configure(
                targetPointLight: playerLight,
                targetSawtoothRingRenderer: ringRenderer,
                targetCameraFollow: cameraFollow,
                targetSurgeController: surge,
                targetSimulationCoordinator: coordinator,
                targetLifecycleController: lifecycle,
                targetRunStateManager: stateManager);
        }
    }
}
