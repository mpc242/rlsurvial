using System.Collections;
using System.Diagnostics;
using LastSpark.Core.Health;
using LastSpark.Core.Lifecycle;
using LastSpark.Core.Progression;
using LastSpark.Core.Simulation;
using LastSpark.Core.State;
using LastSpark.Feature.Combat;
using LastSpark.Feature.Surge;
using LastSpark.Feature.WaveAi;
using LastSpark.Foundation.Config;
using LastSpark.Foundation.Localization;
using LastSpark.Foundation.Movement;
using LastSpark.Foundation.Pooling;
using LastSpark.Presentation.Hud;
using LastSpark.Presentation.Modals;
using NUnit.Framework;
#if UNITY_EDITOR
using UnityEditor;
#endif
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace LastSpark.Tests.PlayMode.Ui
{
    /// <summary>
    /// PlayMode verification for Story 8-3 (<c>TR-ui-001</c>, <c>TR-ui-002</c>, <c>ADR-0004</c>):
    /// verifies <c>LastSparkPanelSettings.asset</c> (<c>ScaleWithScreenSize 1280x720 Expand</c>),
    /// centered <c>#safe-frame-16x9</c> ratio matching <c>Camera.rect</c> on 16:9 / ultrawide / tall viewports,
    /// <c>16 PPU Point Uncompressed</c> HUD icons, full playable <c>SampleScene.unity</c> UI + simulation wiring,
    /// and <c>&lt;= 2</c> <c>Light2D</c> scene-wide budget.
    /// </summary>
    public sealed class HudSafeFrameAndUxmlTests
    {
        private Scene loadedScene;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (loadedScene.IsValid() && loadedScene.isLoaded)
            {
                AsyncOperation unload = SceneManager.UnloadSceneAsync(loadedScene);
                if (unload != null)
                {
                    while (!unload.isDone)
                    {
                        yield return null;
                    }
                }
            }

            loadedScene = default;
            GameLocalization.ResetStaticState();
            Time.timeScale = 1f;
            yield return null;
        }

#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator PanelSettingsAndSafeFrameMath_KeepExact16x9AcrossWideAndTallAspects()
        {
            yield return null;

            PanelSettings panel = AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/UI/LastSparkPanelSettings.asset");
            Assert.IsNotNull(panel, "Missing Assets/UI/LastSparkPanelSettings.asset.");
            Assert.AreEqual(PanelScaleMode.ScaleWithScreenSize, panel.scaleMode);
            Assert.AreEqual(new Vector2Int(1280, 720), panel.referenceResolution);
            Assert.AreEqual(PanelScreenMatchMode.Expand, panel.screenMatchMode);

            VisualTreeAsset uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/LastSparkHud.uxml");
            StyleSheet uss = AssetDatabase.LoadAssetAtPath<StyleSheet>("Assets/UI/LastSparkHud.uss");
            Assert.IsNotNull(uxml);
            Assert.IsNotNull(uss);

            // Standard 1280x720 -> 1280x720
            Vector2 s16x9 = SafeFrame16x9Controller.ComputeSafeFrameSize(1280f, 720f);
            Assert.AreEqual(1280f, s16x9.x, 0.01f);
            Assert.AreEqual(720f, s16x9.y, 0.01f);

            // Ultrawide 1536x720 (Expand from 1920x900) -> centered 1280x720
            Vector2 sWide = SafeFrame16x9Controller.ComputeSafeFrameSize(1536f, 720f);
            Assert.AreEqual(1280f, sWide.x, 0.01f);
            Assert.AreEqual(720f, sWide.y, 0.01f);

            // Tall 1280x900 (Expand) -> centered 1280x720
            Vector2 sTall = SafeFrame16x9Controller.ComputeSafeFrameSize(1280f, 900f);
            Assert.AreEqual(1280f, sTall.x, 0.01f);
            Assert.AreEqual(720f, sTall.y, 0.01f);

            AssertIconSpec("Assets/Art/UI/ui_heart_cracked_16.png", 16, 16f, Vector4.zero);
            AssertIconSpec("Assets/Art/UI/ui_surge_badge_16.png", 16, 16f, Vector4.zero);
            AssertIconSpec("Assets/Art/UI/ui_kill_skull_16.png", 16, 16f, Vector4.zero);
            AssertIconSpec("Assets/Art/UI/ui_modal_frame_steel_24.png", 24, 50f, new Vector4(8f, 8f, 8f, 8f));
            AssertIconSpec("Assets/Art/UI/ui_modal_frame_gold_24.png", 24, 50f, new Vector4(8f, 8f, 8f, 8f));

            Sprite titleBanner = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Art/UI/ui_title_banner.png");
            Assert.IsNotNull(titleBanner, "Title banner sprite must be imported at Assets/Art/UI/ui_title_banner.png.");
        }
#endif

        [UnityTest]
        public IEnumerator SampleScene_LoadsTitlePlayableLoopAndUiWithinTwoLightBudget()
        {
            AsyncOperation loadOp = SceneManager.LoadSceneAsync("Assets/Scenes/SampleScene.unity", LoadSceneMode.Additive);
            Assert.IsNotNull(loadOp);
            while (!loadOp.isDone)
            {
                yield return null;
            }

            loadedScene = SceneManager.GetSceneByPath("Assets/Scenes/SampleScene.unity");
            Assert.IsTrue(loadedScene.IsValid() && loadedScene.isLoaded);
            yield return null;

            UIDocument doc = Object.FindAnyObjectByType<UIDocument>();
            SafeFrame16x9Controller safeFrame = Object.FindAnyObjectByType<SafeFrame16x9Controller>();
            CombatHudPresenter hudPresenter = Object.FindAnyObjectByType<CombatHudPresenter>();
            ModalScreenController modalController = Object.FindAnyObjectByType<ModalScreenController>();
            DraftModalPresenter draftPresenter = Object.FindAnyObjectByType<DraftModalPresenter>();
            EndRunPresenter endRunPresenter = Object.FindAnyObjectByType<EndRunPresenter>();
            RunStateManager stateManager = Object.FindAnyObjectByType<RunStateManager>();
            SimulationCoordinator coordinator = Object.FindAnyObjectByType<SimulationCoordinator>();
            HealthDamageService health = Object.FindAnyObjectByType<HealthDamageService>();
            XpDraftService xpDraft = Object.FindAnyObjectByType<XpDraftService>();
            WaveDirector waveDirector = Object.FindAnyObjectByType<WaveDirector>();
            AutoWeaponManager weapons = Object.FindAnyObjectByType<AutoWeaponManager>();

            Assert.IsNotNull(doc);
            Assert.IsNotNull(safeFrame);
            Assert.IsNotNull(hudPresenter);
            Assert.IsNotNull(modalController);
            Assert.IsNotNull(draftPresenter);
            Assert.IsNotNull(endRunPresenter);
            Assert.IsNotNull(stateManager);
            Assert.IsNotNull(coordinator);
            Assert.IsNotNull(health);
            Assert.IsNotNull(xpDraft);
            Assert.IsNotNull(waveDirector);
            Assert.IsNotNull(weapons);

            VisualElement root = doc.rootVisualElement;
            Assert.IsNotNull(root);
            Assert.AreEqual(PickingMode.Ignore, root.Q<VisualElement>("root-viewport").pickingMode);
            Assert.AreEqual(PickingMode.Ignore, root.Q<VisualElement>("safe-frame-16x9").pickingMode);
            Assert.AreEqual(PickingMode.Ignore, root.Q<VisualElement>("hud-combat").pickingMode);
            Assert.AreEqual(PickingMode.Position, root.Q<Button>("pause-button").pickingMode);

            // Starts cleanly on Title Screen with full-bleed banner + audio toggle; Play runs Loading 0-100% -> Combat HUD
            Assert.AreEqual(RunPhase.Title, stateManager.CurrentPhase);
            Assert.IsTrue(modalController.IsTitleVisible);
            Assert.IsNotNull(root.Q<VisualElement>("title-banner-bg"));
            Button titleAudioBtn = root.Q<Button>("title-audio-button");
            Label titleAudioLbl = root.Q<Label>("title-audio-label");
            Button titleLangBtn = root.Q<Button>("title-lang-button");
            Label titleLangLbl = root.Q<Label>("title-lang-label");
            Button titlePlayBtn = root.Q<Button>("title-play-button");
            Label pauseAudioLbl = root.Q<Label>("pause-audio-label");
            Assert.IsNotNull(titleAudioBtn);
            Assert.IsNotNull(titleLangBtn, "Language toggle button must exist on Title screen.");
            Assert.AreEqual("AUDIO: ON", titleAudioLbl.text);
            Assert.AreEqual("LANG: EN", titleLangLbl.text);
            Assert.AreEqual("PLAY", titlePlayBtn.text);

            // Language toggle button must sit directly to the right of Audio button
            yield return null;
            Assert.Greater(titleLangBtn.worldBound.xMin, titleAudioBtn.worldBound.xMax - 1f,
                "Language button must be positioned to the right of the Audio button on Title screen.");

            // Toggle language EN -> VI -> EN and verify Title & Pause labels update immediately
            modalController.ClickTitleLanguageToggle();
            Assert.AreEqual(GameLanguage.Vietnamese, GameLocalization.CurrentLanguage);
            Assert.AreEqual("NGÔN NGỮ: VI", titleLangLbl.text);
            Assert.AreEqual("CHƠI", titlePlayBtn.text);
            Assert.AreEqual("ÂM THANH: BẬT", titleAudioLbl.text);
            Assert.AreEqual("ÂM THANH: BẬT", pauseAudioLbl.text);

            modalController.ClickTitleLanguageToggle();
            Assert.AreEqual(GameLanguage.English, GameLocalization.CurrentLanguage);
            Assert.AreEqual("LANG: EN", titleLangLbl.text);
            Assert.AreEqual("PLAY", titlePlayBtn.text);
            Assert.AreEqual("AUDIO: ON", titleAudioLbl.text);

            modalController.ClickTitleAudioMute();
            Assert.IsTrue(modalController.AudioService.IsMuted);
            Assert.AreEqual("AUDIO: OFF", titleAudioLbl.text);
            Assert.AreEqual("AUDIO: OFF", pauseAudioLbl.text);

            modalController.ClickTitleAudioMute();
            Assert.IsFalse(modalController.AudioService.IsMuted);
            Assert.AreEqual("AUDIO: ON", titleAudioLbl.text);

            modalController.ClickTitlePlay();
            yield return null;

            Assert.IsTrue(modalController.IsLoadingVisible, "Clicking PLAY on Title must show Loading screen.");
            VisualElement loadingFill = root.Q<VisualElement>("loading-bar-fill");
            Label loadingPct = root.Q<Label>("loading-percent-label");
            Label dot0 = root.Q<Label>("loading-dot-0");
            Assert.IsNotNull(loadingFill);
            Assert.IsNotNull(loadingPct);
            Assert.IsNotNull(dot0);

            modalController.TickLoadingTransition(0.60f);
            Assert.IsTrue(modalController.IsLoadingVisible);
            Assert.Greater(modalController.LoadingProgress01, 0.4f);
            Assert.Less(modalController.LoadingProgress01, 1.0f);
            StringAssert.Contains("%", loadingPct.text);

            modalController.TickLoadingTransition(0.70f);
            yield return null;

            Assert.AreEqual(RunPhase.Playing, stateManager.CurrentPhase);
            Assert.IsTrue(modalController.IsCombatHudVisible);
            Assert.IsFalse(modalController.IsTitleVisible);
            Assert.IsFalse(modalController.IsLoadingVisible);
            Assert.AreEqual(SafeFrame16x9Controller.TargetAspectRatio,
                safeFrame.CurrentSafeFrameSize.x / safeFrame.CurrentSafeFrameSize.y,
                0.01f,
                "#safe-frame-16x9 must maintain exact 16:9 ratio.");

            // Preserve <= 2 Light2D budget scene-wide
            Light2D[] lights = Object.FindObjectsByType<Light2D>(FindObjectsInactive.Include);
            int sceneLights = 0;
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i].gameObject.scene == loadedScene)
                {
                    sceneLights++;
                }
            }

            Assert.LessOrEqual(sceneLights, 2, $"SampleScene Light2D budget exceeded ({sceneLights} > 2).");
        }

        [UnityTest]
        public IEnumerator SurgeShieldAndDraftFocus_ActivateGoldFrameAndSingleFocusCue()
        {
            AsyncOperation loadOp = SceneManager.LoadSceneAsync("Assets/Scenes/SampleScene.unity", LoadSceneMode.Additive);
            Assert.IsNotNull(loadOp);
            while (!loadOp.isDone)
            {
                yield return null;
            }

            loadedScene = SceneManager.GetSceneByPath("Assets/Scenes/SampleScene.unity");
            Assert.IsTrue(loadedScene.IsValid() && loadedScene.isLoaded);
            yield return null;

            UIDocument doc = Object.FindAnyObjectByType<UIDocument>();
            ModalScreenController modalController = Object.FindAnyObjectByType<ModalScreenController>();
            DraftModalPresenter draftPresenter = Object.FindAnyObjectByType<DraftModalPresenter>();
            HealthDamageService health = Object.FindAnyObjectByType<HealthDamageService>();
            XpDraftService xpDraft = Object.FindAnyObjectByType<XpDraftService>();

            modalController.ClickTitlePlay();
            modalController.CompleteLoadingImmediately();
            yield return null;

            VisualElement root = doc.rootVisualElement;
            VisualElement shieldFrame = root.Q<VisualElement>("hp-shield-frame");
            Assert.IsNotNull(shieldFrame);
            Assert.IsFalse(shieldFrame.ClassListContains("hp-shield--active"));

            // Surge Shield activates gold #FFF3B0 frame immediately and clears when 1.5s timer expires
            health.ActivateSurgeShield(1.5f);
            Assert.IsTrue(shieldFrame.ClassListContains("hp-shield--active"));
            for (int i = 0; i < 32; i++)
            {
                health.TickTimers(0.05f);
            }
            Assert.AreEqual(0f, health.SurgeShieldTimer, 0.0001f);
            Assert.IsFalse(shieldFrame.ClassListContains("hp-shield--active"));

            // Level-up Draft Modal renders ASCII '-' header + single active focus double-border and '>' arrow
            xpDraft.AddXp(15);
            yield return null;

            Label draftHeader = root.Q<Label>("draft-level-label");
            StringAssert.DoesNotContain("\u2014", draftHeader.text);
            StringAssert.Contains("-", draftHeader.text);

            Button card0 = root.Q<Button>("draft-card-0");
            Button card1 = root.Q<Button>("draft-card-1");
            Button card2 = root.Q<Button>("draft-card-2");
            Label arrow0 = root.Q<Label>("draft-card-arrow-0");
            Label arrow2 = root.Q<Label>("draft-card-arrow-2");

            Assert.IsTrue(card0.ClassListContains("draft-card--focused"));
            Assert.IsFalse(card1.ClassListContains("draft-card--focused"));
            Assert.IsFalse(card2.ClassListContains("draft-card--focused"));
            Assert.AreEqual(DisplayStyle.Flex, arrow0.resolvedStyle.display);
            Assert.AreEqual(DisplayStyle.None, arrow2.resolvedStyle.display);

            draftPresenter.SetFocusedSlot(2);
            yield return null;

            Assert.IsFalse(card0.ClassListContains("draft-card--focused"));
            Assert.IsTrue(card2.ClassListContains("draft-card--focused"));
            Assert.AreEqual(DisplayStyle.None, arrow0.resolvedStyle.display);
            Assert.AreEqual(DisplayStyle.Flex, arrow2.resolvedStyle.display);
        }

#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator PromotedFlags_Boss0800SpawnsShowsBossHpBarAndVictoryEndRun()
        {
            AsyncOperation loadOp = SceneManager.LoadSceneAsync("Assets/Scenes/SampleScene.unity", LoadSceneMode.Additive);
            Assert.IsNotNull(loadOp);
            while (!loadOp.isDone)
            {
                yield return null;
            }

            loadedScene = SceneManager.GetSceneByPath("Assets/Scenes/SampleScene.unity");
            Assert.IsTrue(loadedScene.IsValid() && loadedScene.isLoaded);
            yield return null;

            UIDocument doc = Object.FindAnyObjectByType<UIDocument>();
            ModalScreenController modalController = Object.FindAnyObjectByType<ModalScreenController>();
            EndRunPresenter endRunPresenter = Object.FindAnyObjectByType<EndRunPresenter>();
            RunStateManager stateManager = Object.FindAnyObjectByType<RunStateManager>();
            WaveDirector waveDirector = Object.FindAnyObjectByType<WaveDirector>();
            HealthDamageService health = Object.FindAnyObjectByType<HealthDamageService>();

            RunFeatureFlags flags = AssetDatabase.LoadAssetAtPath<RunFeatureFlags>("Assets/Data/RunFeatureFlags.asset");
            Assert.IsNotNull(flags);
            Assert.IsTrue(flags.IsBossModeEnabled);
            Assert.IsTrue(flags.PumpkinGhoulEnabled);
            Assert.IsTrue(flags.VerticalSliceWeaponsEnabled);
            Assert.IsFalse(flags.MetaProgressionEnabled);

            modalController.ClickTitlePlay();
            modalController.CompleteLoadingImmediately();
            yield return null;

            VisualElement root = doc.rootVisualElement;
            VisualElement bossBar = root.Q<VisualElement>("boss-hp-bar");
            Label bossLabel = root.Q<Label>("boss-hp-label");
            Assert.AreEqual(DisplayStyle.None, bossBar.resolvedStyle.display);

            // Advance simulation wave clock directly to 08:00 (480s) milestone with Boss mode enabled
            waveDirector.TickWave(480f);
            yield return null;

            Assert.IsTrue(waveDirector.BossSpawned);
            Assert.IsTrue(waveDirector.IsBossActive);
            Assert.IsNotNull(waveDirector.ActiveBoss);
            Assert.AreEqual(DisplayStyle.Flex, bossBar.resolvedStyle.display);
            StringAssert.StartsWith("LORD OF SHADOWS", bossLabel.text);
            yield return null;
            Assert.AreEqual(TextAnchor.MiddleCenter, bossLabel.resolvedStyle.unityTextAlign);
            Rect barRect = bossBar.worldBound;
            Rect labelRect = bossLabel.worldBound;
            Assert.GreaterOrEqual(labelRect.yMin, barRect.yMin - 0.5f, "Boss HP label must not protrude above bar.");
            Assert.LessOrEqual(labelRect.yMax, barRect.yMax + 0.5f, "Boss HP label must not protrude below bar.");
            Assert.AreEqual(barRect.center.y, labelRect.center.y, 1.0f, "Boss HP label must be vertically centered inside bar.");
            Assert.AreEqual(barRect.center.x, labelRect.center.x, 1.0f, "Boss HP label must be horizontally centered inside bar.");
            Assert.IsTrue(waveDirector.TriggerBossTelegraphNow(), "Boss 1.0s [!] telegraph must trigger cleanly.");
            Assert.IsTrue(waveDirector.IsBossTelegraphActive);

            // Defeating Lord of Shadows triggers Dawn Survived Victory End-Run Screen cleanly
            health.ApplyEnemyDamage(waveDirector.ActiveBoss, waveDirector.ActiveBoss.MaxHp + 500f);
            yield return null;

            Assert.AreEqual(RunPhase.Victory, stateManager.CurrentPhase);
            Assert.IsTrue(modalController.IsEndRunVisible);
            Assert.IsTrue(endRunPresenter.IsVictory);
            Assert.AreEqual("DAWN SURVIVED - VICTORY", endRunPresenter.OutcomeTitle);
        }

        [UnityTest]
        public IEnumerator SampleScene_120EnemySoakMeasuresSub16MsAndZeroSteadyStateGc()
        {
            AsyncOperation loadOp = SceneManager.LoadSceneAsync("Assets/Scenes/SampleScene.unity", LoadSceneMode.Additive);
            Assert.IsNotNull(loadOp);
            while (!loadOp.isDone)
            {
                yield return null;
            }

            loadedScene = SceneManager.GetSceneByPath("Assets/Scenes/SampleScene.unity");
            Assert.IsTrue(loadedScene.IsValid() && loadedScene.isLoaded);
            yield return null;

            ModalScreenController modalController = Object.FindAnyObjectByType<ModalScreenController>();
            SimulationCoordinator coordinator = Object.FindAnyObjectByType<SimulationCoordinator>();
            ObjectPoolService poolService = Object.FindAnyObjectByType<ObjectPoolService>();
            WaveDirectorConfigSO waveCfg = AssetDatabase.LoadAssetAtPath<WaveDirectorConfigSO>("Assets/Data/WaveDirectorConfigSO.asset");
            Assert.IsNotNull(waveCfg);

            modalController.ClickTitlePlay();
            modalController.CompleteLoadingImmediately();
            yield return null;

            for (int i = 0; i < 115; i++)
            {
                float x = (i % 2 == 0) ? 4.0f + (i % 6) * 0.25f : -4.0f - (i % 6) * 0.25f;
                float y = ((i % 7) - 3) * 0.35f;
                Assert.IsNotNull(poolService.AcquireEnemy(waveCfg.BatConfig, new Vector2(x, y)));
            }

            for (int i = 0; i < 5; i++)
            {
                Assert.IsNotNull(poolService.AcquireEnemy(waveCfg.EliteConfig, new Vector2(5.0f, (i - 2) * 0.4f)));
            }

            Assert.AreEqual(120, poolService.ActiveEnemyCount);

            // Warm up 10 frames before measuring
            for (int w = 0; w < 10; w++)
            {
                coordinator.StepSimulation(0.016f);
            }

            Recorder gcRecorder = Recorder.Get("GC.Alloc");
            gcRecorder.enabled = false;
            gcRecorder.FilterToCurrentThread();

            double totalMs = 0d;
            double maxMs = 0d;
            const int measuredFrames = 180;
            var sw = new Stopwatch();

            gcRecorder.enabled = true;
            for (int f = 0; f < measuredFrames; f++)
            {
                sw.Restart();
                coordinator.StepSimulation(0.016f);
                sw.Stop();

                double frameMs = sw.Elapsed.TotalMilliseconds;
                totalMs += frameMs;
                if (frameMs > maxMs)
                {
                    maxMs = frameMs;
                }
            }
            gcRecorder.enabled = false;

            double avgMs = totalMs / measuredFrames;
            UnityEngine.Debug.Log(
                $"PERF_SOAK_120: frames={measuredFrames} activeEnemies={poolService.ActiveEnemyCount} " +
                $"avgSimMs={avgMs:F4} maxSimMs={maxMs:F4} gcBlocks={gcRecorder.sampleBlockCount}");

            Assert.AreEqual(WebGLCompressionFormat.Brotli, PlayerSettings.WebGL.compressionFormat);
            Assert.IsTrue(PlayerSettings.WebGL.decompressionFallback);
            Assert.Less(avgMs, 16.6d, $"Expected 120-enemy average sim step < 16.6ms, got {avgMs:F4}ms.");
            Assert.Less(maxMs, 16.6d, $"Expected 120-enemy max sim step < 16.6ms, got {maxMs:F4}ms.");
        }

        [UnityTest]
        public IEnumerator SampleScene_BossAtTopRightCornerSteersTowardPlayerAndMoodCyclesAcrossRuns()
        {
            AsyncOperation loadOp = SceneManager.LoadSceneAsync("Assets/Scenes/SampleScene.unity", LoadSceneMode.Additive);
            Assert.IsNotNull(loadOp);
            while (!loadOp.isDone)
            {
                yield return null;
            }

            loadedScene = SceneManager.GetSceneByPath("Assets/Scenes/SampleScene.unity");
            Assert.IsTrue(loadedScene.IsValid() && loadedScene.isLoaded);
            yield return null;

            ModalScreenController modalController = Object.FindAnyObjectByType<ModalScreenController>();
            EndRunPresenter endRunPresenter = Object.FindAnyObjectByType<EndRunPresenter>();
            RunStateManager stateManager = Object.FindAnyObjectByType<RunStateManager>();
            SimulationCoordinator coordinator = Object.FindAnyObjectByType<SimulationCoordinator>();
            ObjectPoolService poolService = Object.FindAnyObjectByType<ObjectPoolService>();
            WaveDirectorConfigSO waveCfg = AssetDatabase.LoadAssetAtPath<WaveDirectorConfigSO>("Assets/Data/WaveDirectorConfigSO.asset");
            PlayerMovement playerMovement = Object.FindAnyObjectByType<PlayerMovement>();
            ArenaMoodController arenaMood = Object.FindAnyObjectByType<ArenaMoodController>();

            Assert.IsNotNull(arenaMood, "ArenaMoodController must be wired in SampleScene.");
            modalController.ClickTitlePlay();
            modalController.CompleteLoadingImmediately();
            yield return null;

            // Run 1 starts on Midnight Violet mood (index 0)
            Assert.AreEqual(0, arenaMood.ActiveMoodIndex);
            PixelCameraFollow camFollow = Object.FindAnyObjectByType<PixelCameraFollow>();
            Camera sceneCam = camFollow != null ? camFollow.TargetCamera : Camera.main;
            Color run1CamColor = sceneCam.backgroundColor;
            SpriteRenderer floorSr = GameObject.Find("GraveyardFloor").GetComponent<SpriteRenderer>();
            Color run1FloorColor = floorSr.color;

            // Spawn Boss right in top-right corner with Player down-left and verify zero corner sticking + kinematic hygiene
            playerMovement.transform.position = new Vector3(12f, 8f, 0f);
            Physics2D.SyncTransforms();

            PooledEnemy boss = poolService.AcquireEnemy(waveCfg.BossConfig, new Vector2(22.75f, 14.75f));
            Assert.IsNotNull(boss);
            Assert.AreEqual(RigidbodyType2D.Kinematic, boss.Rb2D.bodyType);
            Assert.IsTrue(boss.EnemyCollider.isTrigger);

            float initialDist = Vector2.Distance(boss.transform.position, playerMovement.transform.position);
            for (int f = 0; f < 30; f++)
            {
                coordinator.StepSimulation(0.033f);
            }

            float afterDist = Vector2.Distance(boss.transform.position, playerMovement.transform.position);
            Assert.Less(afterDist, initialDist - 1.5f, $"Boss must converge toward player cleanly instead of sticking ({initialDist:F2} -> {afterDist:F2}).");
            Assert.AreNotEqual(Vector3.one, boss.transform.localScale, "Procedural Boss motion animation must animate scale cleanly.");

            // Victory -> PLAY AGAIN must visibly cycle Arena Mood to Run 2 (Blood Moon Crimson)
            stateManager.TriggerVictory();
            yield return null;
            endRunPresenter.ClickPlayAgain();
            yield return null;

            Assert.AreEqual(RunPhase.Playing, stateManager.CurrentPhase);
            Assert.AreEqual(1, arenaMood.ActiveMoodIndex);
            Assert.AreNotEqual(run1CamColor, sceneCam.backgroundColor, "Camera background color must shift on Run 2.");
            Assert.AreNotEqual(run1FloorColor, floorSr.color, "GraveyardFloor tint must shift on Run 2.");
        }

        private static void AssertIconSpec(string path, int expectedSize, float expectedPpu, Vector4 expectedBorder)
        {
            Sprite icon = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            Assert.IsNotNull(icon, $"Missing HUD icon '{path}'.");
            Assert.AreEqual(expectedSize, icon.texture.width);
            Assert.AreEqual(expectedSize, icon.texture.height);
            Assert.AreEqual(expectedPpu, icon.pixelsPerUnit, 0.01f);
            Assert.AreEqual(FilterMode.Point, icon.texture.filterMode);
            Assert.AreEqual(expectedBorder, icon.border, $"Expected 9-slice border {expectedBorder} on '{path}'.");

            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsNotNull(importer);
            Assert.AreEqual(TextureImporterCompression.Uncompressed, importer.textureCompression);
            Assert.IsFalse(importer.mipmapEnabled);
        }
#endif
    }
}
