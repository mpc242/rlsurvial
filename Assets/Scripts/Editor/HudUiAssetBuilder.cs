using System.IO;
using LastSpark.Core.Health;
using LastSpark.Core.Lifecycle;
using LastSpark.Core.Progression;
using LastSpark.Core.Simulation;
using LastSpark.Core.State;
using LastSpark.Feature.Combat;
using LastSpark.Feature.Surge;
using LastSpark.Feature.WaveAi;
using LastSpark.Foundation.Config;
using LastSpark.Foundation.Input;
using LastSpark.Foundation.Movement;
using LastSpark.Foundation.Pooling;
using LastSpark.Presentation.Audio;
using LastSpark.Presentation.Hud;
using LastSpark.Presentation.Modals;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace LastSpark.Editor
{
    /// <summary>
    /// Generates crisp <c>16 PPU Point</c> HUD pixel icons under <c>Assets/Art/UI/</c>, configures
    /// <c>Assets/UI/LastSparkPanelSettings.asset</c> (<c>ScaleWithScreenSize 1280x720 Expand</c>), binds
    /// <c>LastSparkHud.uxml</c> + <c>LastSparkHud.uss</c>, wires all UI Presenters and the full playable
    /// <c>Title -> WaveDirector -> AutoWeapon/Surge -> HUD/Draft/Pause -> EndRun</c> loop into
    /// <c>SampleScene.unity</c> for Story 8-3 (<c>TR-ui-001</c>, <c>TR-ui-002</c>, <c>ADR-0004</c>, <c>ADR-0005</c>)
    /// while preserving <c>&lt;= 2</c> <see cref="Light2D"/> scene-wide.
    /// </summary>
    public static class HudUiAssetBuilder
    {
        public const string UiArtDirectory = "Assets/Art/UI";
        public const string UiDirectory = "Assets/UI";
        public const string SampleScenePath = PixelCameraPreviewBuilder.SampleScenePath;

        public const string CrackedHeartIconPath = UiArtDirectory + "/ui_heart_cracked_16.png";
        public const string SurgeBadgeIconPath = UiArtDirectory + "/ui_surge_badge_16.png";
        public const string KillSkullIconPath = UiArtDirectory + "/ui_kill_skull_16.png";
        public const string ModalFrameSteelPath = UiArtDirectory + "/ui_modal_frame_steel_24.png";
        public const string ModalFrameGoldPath = UiArtDirectory + "/ui_modal_frame_gold_24.png";
        public const string TitleBannerPath = UiArtDirectory + "/ui_title_banner.png";

        private const string LegacyHeartPath = UiArtDirectory + "/CrackedHeartIcon.png";
        private const string LegacySurgePath = UiArtDirectory + "/SurgeBadgeIcon.png";
        private const string LegacySkullPath = UiArtDirectory + "/KillSkullIcon.png";

        public const string PanelSettingsPath = UiDirectory + "/LastSparkPanelSettings.asset";
        public const string ThemeStyleSheetPath = UiDirectory + "/LastSparkTheme.tss";
        public const string HudUxmlPath = UiDirectory + "/LastSparkHud.uxml";
        public const string HudUssPath = UiDirectory + "/LastSparkHud.uss";
        public const string PoolConfigAssetPath = "Assets/Data/PoolConfigSO.asset";

        private delegate void PixelPainter(Color32[] pixels, int width, int height);

        [MenuItem("LastSpark/Build/Generate HUD UI Toolkit & Playable Scene")]
        public static void Build()
        {
            EnsureFolderExists("Assets/Art");
            EnsureFolderExists(UiArtDirectory);
            EnsureFolderExists(UiDirectory);
            EnsureFolderExists("Assets/Data");

            MigrateLegacyIconAsset(LegacyHeartPath, CrackedHeartIconPath);
            MigrateLegacyIconAsset(LegacySurgePath, SurgeBadgeIconPath);
            MigrateLegacyIconAsset(LegacySkullPath, KillSkullIconPath);

            Sprite heartIcon = CreateIconSprite(CrackedHeartIconPath, 16, 16f, Vector4.zero, PaintCrackedHeart);
            Sprite surgeIcon = CreateIconSprite(SurgeBadgeIconPath, 16, 16f, Vector4.zero, PaintSurgeFlame);
            Sprite skullIcon = CreateIconSprite(KillSkullIconPath, 16, 16f, Vector4.zero, PaintSkullIcon);
            Sprite steelFrame = CreateIconSprite(ModalFrameSteelPath, 24, 50f, new Vector4(8f, 8f, 8f, 8f), PaintChamferedSteelFrame);
            Sprite goldFrame = CreateIconSprite(ModalFrameGoldPath, 24, 50f, new Vector4(8f, 8f, 8f, 8f), PaintChamferedGoldFrame);
            Sprite titleBanner = ConfigureTitleBannerSprite(TitleBannerPath);
            AudioAssetBuilder.Build();

            VisualTreeAsset uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(HudUxmlPath);
            StyleSheet uss = AssetDatabase.LoadAssetAtPath<StyleSheet>(HudUssPath);
            PanelSettings panelSettings = UpsertPanelSettings();

            if (heartIcon == null || surgeIcon == null || skullIcon == null ||
                steelFrame == null || goldFrame == null || titleBanner == null ||
                uxml == null || uss == null || panelSettings == null)
            {
                Debug.LogError("[HudUiAssetBuilder] Missing required UI Toolkit assets or pixel icons.");
                ExitBatchModeOnFailure();
                return;
            }

            AppendIconRulesToUss();
            AssetDatabase.ImportAsset(HudUssPath, ImportAssetOptions.ForceUpdate);
            AssetDatabase.ImportAsset(HudUxmlPath, ImportAssetOptions.ForceUpdate);
            uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(HudUxmlPath);

            if (!File.Exists(Path.GetFullPath(SampleScenePath)))
            {
                WaveEnemyAssetBuilder.Build();
            }

            Scene scene = EditorSceneManager.OpenScene(SampleScenePath, OpenSceneMode.Single);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                Debug.LogError($"[HudUiAssetBuilder] Failed to open '{SampleScenePath}'.");
                ExitBatchModeOnFailure();
                return;
            }

            if (!WireFullPlayableLoopAndUi(scene, panelSettings, uxml))
            {
                ExitBatchModeOnFailure();
                return;
            }

            if (!EditorSceneManager.SaveScene(scene, SampleScenePath))
            {
                Debug.LogError($"[HudUiAssetBuilder] Failed to save '{SampleScenePath}'.");
                ExitBatchModeOnFailure();
                return;
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[HudUiAssetBuilder] Configured '{PanelSettingsPath}', '{HudUxmlPath}', '{HudUssPath}', and full playable loop + UI in '{SampleScenePath}'.");
        }

        private static PanelSettings UpsertPanelSettings()
        {
            EnsureDefaultThemeFile();
            ThemeStyleSheet tss = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(ThemeStyleSheetPath);

            PanelSettings panel = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
            if (panel == null)
            {
                panel = ScriptableObject.CreateInstance<PanelSettings>();
                AssetDatabase.CreateAsset(panel, PanelSettingsPath);
            }

            panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panel.referenceResolution = new Vector2Int(1280, 720);
            panel.screenMatchMode = PanelScreenMatchMode.Expand;
            panel.match = 0.5f;
            panel.sortingOrder = 10f;
            if (tss != null)
            {
                panel.themeStyleSheet = tss;
            }

            EditorUtility.SetDirty(panel);
            return panel;
        }

        private static void EnsureDefaultThemeFile()
        {
            string fullPath = Path.GetFullPath(ThemeStyleSheetPath);
            const string themeContent = "@import url(\"unity-theme://default\");\n";
            if (!File.Exists(fullPath) || File.ReadAllText(fullPath) != themeContent)
            {
                File.WriteAllText(fullPath, themeContent);
                AssetDatabase.ImportAsset(ThemeStyleSheetPath, ImportAssetOptions.ForceUpdate);
            }
        }

        private static void AppendIconRulesToUss()
        {
            string fullPath = Path.GetFullPath(HudUssPath);
            string existing = File.ReadAllText(fullPath);
            string additions = string.Empty;

            if (!existing.Contains("ui_heart_cracked_16.png"))
            {
                additions +=
                    "\n.hp-cracked-heart {\n" +
                    $"    background-image: url(\"project://database/{CrackedHeartIconPath}\");\n" +
                    "}\n" +
                    "\n.surge-badge-icon {\n" +
                    $"    background-image: url(\"project://database/{SurgeBadgeIconPath}\");\n" +
                    "}\n" +
                    "\n.kill-skull-icon {\n" +
                    $"    background-image: url(\"project://database/{KillSkullIconPath}\");\n" +
                    "}\n";
            }

            if (!existing.Contains("BossLordOfShadowsEnemy.png"))
            {
                additions +=
                    "\n.boss-dialogue-icon {\n" +
                    "    background-image: url(\"project://database/Assets/Art/Enemies/BossLordOfShadowsEnemy.png\");\n" +
                    "}\n";
            }

            if (!string.IsNullOrEmpty(additions))
            {
                File.WriteAllText(fullPath, existing + additions);
            }
        }

        private static void MigrateLegacyIconAsset(string oldPath, string newPath)
        {
            if (File.Exists(Path.GetFullPath(oldPath)) && !File.Exists(Path.GetFullPath(newPath)))
            {
                string error = AssetDatabase.MoveAsset(oldPath, newPath);
                if (!string.IsNullOrEmpty(error))
                {
                    Debug.LogWarning($"[HudUiAssetBuilder] Could not move '{oldPath}' -> '{newPath}': {error}");
                }
            }
        }

        private static bool WireFullPlayableLoopAndUi(
            Scene scene,
            PanelSettings panelSettings,
            VisualTreeAsset uxml)
        {
            PlayerMovement playerMovement = Object.FindAnyObjectByType<PlayerMovement>();
            if (playerMovement == null)
            {
                Debug.LogError("[HudUiAssetBuilder] PlayerMovement not found in SampleScene.");
                return false;
            }

            if (!ValidateSceneLightBudget(scene))
            {
                return false;
            }

            DisableShowcaseFlag<HitFlashPreviewShowcase>();
            DisableShowcaseFlag<AutoWeaponPreviewShowcase>();
            DisableShowcaseFlag<WaveEnemyPreviewShowcase>();
            DisableShowcaseFlag<HitFlashPreviewShowcase>();

            GameObject playerGo = playerMovement.gameObject;
            PlayerInputReader inputReader = Object.FindAnyObjectByType<PlayerInputReader>();
            ArenaBounds arenaBounds = Object.FindAnyObjectByType<ArenaBounds>();
            RunStateManager stateManager = Object.FindAnyObjectByType<RunStateManager>();
            RunLifecycleController lifecycle = Object.FindAnyObjectByType<RunLifecycleController>();
            PixelCameraFollow cameraFollow = Object.FindAnyObjectByType<PixelCameraFollow>();

            if (stateManager != null)
            {
                var smSer = new SerializedObject(stateManager);
                smSer.FindProperty("initialPhase").enumValueIndex = (int)RunPhase.Title;
                smSer.FindProperty("playerMovement").objectReferenceValue = playerMovement;
                smSer.FindProperty("inputReader").objectReferenceValue = inputReader;
                smSer.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(stateManager.gameObject);
            }

            SurgePreviewShowcase surgeShowcase = Object.FindAnyObjectByType<SurgePreviewShowcase>();
            if (surgeShowcase != null)
            {
                var ssSer = new SerializedObject(surgeShowcase);
                ssSer.FindProperty("keepSteadyShowcase").boolValue = true;
                ssSer.FindProperty("runStateManager").objectReferenceValue = stateManager;
                ssSer.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(surgeShowcase.gameObject);
            }

            // Ensure PoolConfigSO + ObjectPoolService exist in scene
            PoolConfigSO poolCfg = AssetDatabase.LoadAssetAtPath<PoolConfigSO>(PoolConfigAssetPath);
            if (poolCfg == null)
            {
                poolCfg = PoolConfigSO.CreateDefaultRuntimeInstance();
                AssetDatabase.CreateAsset(poolCfg, PoolConfigAssetPath);
            }

            GameObject poolGo = FindOrCreateRoot(scene, "ObjectPoolService");
            if (!poolGo.TryGetComponent(out ObjectPoolService poolService))
            {
                poolService = poolGo.AddComponent<ObjectPoolService>();
            }

            var poolSer = new SerializedObject(poolService);
            poolSer.FindProperty("config").objectReferenceValue = poolCfg;
            poolSer.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(poolGo);

            if (lifecycle != null)
            {
                var lcSer = new SerializedObject(lifecycle);
                lcSer.FindProperty("poolService").objectReferenceValue = poolService;
                lcSer.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(lifecycle.gameObject);
            }

            // SimulationCoordinator
            GameObject coordGo = FindOrCreateRoot(scene, "SimulationCoordinator");
            if (!coordGo.TryGetComponent(out SimulationCoordinator coordinator))
            {
                coordinator = coordGo.AddComponent<SimulationCoordinator>();
            }

            var coordSer = new SerializedObject(coordinator);
            coordSer.FindProperty("runStateManager").objectReferenceValue = stateManager;
            coordSer.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(coordGo);

            // HealthDamageService
            GameObject healthGo = FindOrCreateRoot(scene, "HealthDamageService");
            if (!healthGo.TryGetComponent(out HealthDamageService healthService))
            {
                healthService = healthGo.AddComponent<HealthDamageService>();
            }

            Material hitFlashMat = AssetDatabase.LoadAssetAtPath<Material>(HitFlashAssetBuilder.MaterialAssetPath);
            var hSer = new SerializedObject(healthService);
            hSer.FindProperty("contactOrigin").objectReferenceValue = playerGo.transform;
            hSer.FindProperty("poolService").objectReferenceValue = poolService;
            hSer.FindProperty("hitFlashMaterial").objectReferenceValue = hitFlashMat;
            hSer.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(healthGo);

            // XpDraftService
            RunFeatureFlags flags = AssetDatabase.LoadAssetAtPath<RunFeatureFlags>(XpGemAssetBuilder.FeatureFlagsAssetPath);
            XpDraftConfigSO xpCfg = AssetDatabase.LoadAssetAtPath<XpDraftConfigSO>(XpGemAssetBuilder.ConfigAssetPath);
            Sprite smallGem = AssetDatabase.LoadAssetAtPath<Sprite>(XpGemAssetBuilder.SmallGemPath);
            Sprite largeGem = AssetDatabase.LoadAssetAtPath<Sprite>(XpGemAssetBuilder.LargeGemPath);

            GameObject xpGo = FindOrCreateRoot(scene, "XpDraftService");
            if (!xpGo.TryGetComponent(out XpDraftService xpDraft))
            {
                xpDraft = xpGo.AddComponent<XpDraftService>();
            }

            AutoWeaponManager weaponManager = Object.FindAnyObjectByType<AutoWeaponManager>();
            var xpSer = new SerializedObject(xpDraft);
            xpSer.FindProperty("poolService").objectReferenceValue = poolService;
            xpSer.FindProperty("playerTransform").objectReferenceValue = playerGo.transform;
            xpSer.FindProperty("config").objectReferenceValue = xpCfg;
            xpSer.FindProperty("featureFlags").objectReferenceValue = flags;
            xpSer.FindProperty("runStateManager").objectReferenceValue = stateManager;
            xpSer.FindProperty("healthServiceBehaviour").objectReferenceValue = healthService;
            xpSer.FindProperty("autoWeaponServiceBehaviour").objectReferenceValue = weaponManager;
            xpSer.FindProperty("smallTierSpriteOverride").objectReferenceValue = smallGem;
            xpSer.FindProperty("largeTierSpriteOverride").objectReferenceValue = largeGem;
            xpSer.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(xpGo);

            // Re-wire Feature components cleanly onto Scene's pool/coord/health/xp instances
            if (weaponManager != null)
            {
                var wmSer = new SerializedObject(weaponManager);
                wmSer.FindProperty("healthServiceBehaviour").objectReferenceValue = healthService;
                wmSer.FindProperty("poolService").objectReferenceValue = poolService;
                wmSer.FindProperty("simulationCoordinator").objectReferenceValue = coordinator;
                wmSer.FindProperty("runStateManager").objectReferenceValue = stateManager;
                wmSer.FindProperty("runLifecycleController").objectReferenceValue = lifecycle;
                wmSer.FindProperty("xpDraftService").objectReferenceValue = xpDraft;
                wmSer.FindProperty("arenaBounds").objectReferenceValue = arenaBounds;
                wmSer.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(weaponManager.gameObject);
            }

            LastBreathSurgeController surge = Object.FindAnyObjectByType<LastBreathSurgeController>();
            if (surge != null)
            {
                var sgSer = new SerializedObject(surge);
                sgSer.FindProperty("healthServiceBehaviour").objectReferenceValue = healthService;
                sgSer.FindProperty("simulationCoordinator").objectReferenceValue = coordinator;
                sgSer.FindProperty("runStateManager").objectReferenceValue = stateManager;
                sgSer.FindProperty("runLifecycleController").objectReferenceValue = lifecycle;
                sgSer.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(surge.gameObject);
            }

            SurgeVisualFeedback surgeVisual = Object.FindAnyObjectByType<SurgeVisualFeedback>();
            if (surgeVisual != null)
            {
                var svSer = new SerializedObject(surgeVisual);
                svSer.FindProperty("simulationCoordinator").objectReferenceValue = coordinator;
                svSer.FindProperty("runLifecycleController").objectReferenceValue = lifecycle;
                svSer.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(surgeVisual.gameObject);
            }

            WaveDirector waveDirector = Object.FindAnyObjectByType<WaveDirector>();
            if (waveDirector != null)
            {
                var wdSer = new SerializedObject(waveDirector);
                wdSer.FindProperty("poolService").objectReferenceValue = poolService;
                wdSer.FindProperty("simulationCoordinator").objectReferenceValue = coordinator;
                wdSer.FindProperty("runStateManager").objectReferenceValue = stateManager;
                wdSer.FindProperty("runLifecycleController").objectReferenceValue = lifecycle;
                wdSer.FindProperty("arenaBounds").objectReferenceValue = arenaBounds;
                wdSer.FindProperty("playerTransform").objectReferenceValue = playerGo.transform;
                wdSer.FindProperty("healthServiceBehaviour").objectReferenceValue = healthService;
                wdSer.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(waveDirector.gameObject);
            }

            EnemySteering2D steering = Object.FindAnyObjectByType<EnemySteering2D>();
            if (steering != null)
            {
                var stSer = new SerializedObject(steering);
                stSer.FindProperty("poolService").objectReferenceValue = poolService;
                stSer.FindProperty("simulationCoordinator").objectReferenceValue = coordinator;
                stSer.FindProperty("runStateManager").objectReferenceValue = stateManager;
                stSer.FindProperty("runLifecycleController").objectReferenceValue = lifecycle;
                stSer.FindProperty("arenaBounds").objectReferenceValue = arenaBounds;
                stSer.FindProperty("playerTransform").objectReferenceValue = playerGo.transform;
                stSer.FindProperty("waveDirector").objectReferenceValue = waveDirector;
                stSer.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(steering.gameObject);
            }

            BossTelegraphVisual teleVisual = Object.FindAnyObjectByType<BossTelegraphVisual>();
            if (teleVisual != null)
            {
                var tvSer = new SerializedObject(teleVisual);
                tvSer.FindProperty("runLifecycleController").objectReferenceValue = lifecycle;
                tvSer.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(teleVisual.gameObject);
            }

            // UIDocument + SafeFrame + All 4 UI Presenters + SceneGameplayBootstrapper
            GameObject uiRootGo = FindOrCreateRoot(scene, "LastSparkHUD");
            if (!uiRootGo.TryGetComponent(out UIDocument uiDoc))
            {
                uiDoc = uiRootGo.AddComponent<UIDocument>();
            }

            uiDoc.panelSettings = panelSettings;
            uiDoc.visualTreeAsset = uxml;

            if (!uiRootGo.TryGetComponent(out SafeFrame16x9Controller safeFrame))
            {
                safeFrame = uiRootGo.AddComponent<SafeFrame16x9Controller>();
            }

            var sfSer = new SerializedObject(safeFrame);
            sfSer.FindProperty("uiDocument").objectReferenceValue = uiDoc;
            sfSer.FindProperty("cameraFollow").objectReferenceValue = cameraFollow;
            sfSer.ApplyModifiedPropertiesWithoutUndo();

            if (!uiRootGo.TryGetComponent(out CombatHudPresenter hudPresenter))
            {
                hudPresenter = uiRootGo.AddComponent<CombatHudPresenter>();
            }

            var hpSer = new SerializedObject(hudPresenter);
            hpSer.FindProperty("uiDocument").objectReferenceValue = uiDoc;
            hpSer.FindProperty("runStateManager").objectReferenceValue = stateManager;
            hpSer.FindProperty("runLifecycleController").objectReferenceValue = lifecycle;
            hpSer.FindProperty("autoWeaponManager").objectReferenceValue = weaponManager;
            hpSer.FindProperty("xpDraftService").objectReferenceValue = xpDraft;
            hpSer.FindProperty("healthDamageService").objectReferenceValue = healthService;
            hpSer.FindProperty("surgeController").objectReferenceValue = surge;
            hpSer.ApplyModifiedPropertiesWithoutUndo();

            if (!uiRootGo.TryGetComponent(out GameAudioDirector audioDirector))
            {
                audioDirector = uiRootGo.AddComponent<GameAudioDirector>();
            }

            var adSer = new SerializedObject(audioDirector);
            adSer.FindProperty("runStateManager").objectReferenceValue = stateManager;
            adSer.FindProperty("runLifecycleController").objectReferenceValue = lifecycle;
            adSer.FindProperty("titleMusicClip").objectReferenceValue = AssetDatabase.LoadAssetAtPath<AudioClip>(AudioAssetBuilder.TitleBgmPath);
            adSer.FindProperty("gameplayMusicClip").objectReferenceValue = AssetDatabase.LoadAssetAtPath<AudioClip>(AudioAssetBuilder.GameplayBgmPath);
            adSer.FindProperty("bossDialogueNormalClip").objectReferenceValue = AssetDatabase.LoadAssetAtPath<AudioClip>(AudioAssetBuilder.BossNormalVoicePath);
            adSer.FindProperty("bossDialoguePhase2Clip").objectReferenceValue = AssetDatabase.LoadAssetAtPath<AudioClip>(AudioAssetBuilder.BossPhase2VoicePath);
            adSer.FindProperty("uiClickClip").objectReferenceValue = AssetDatabase.LoadAssetAtPath<AudioClip>(AudioAssetBuilder.UiClickSfxPath);
            adSer.FindProperty("weaponShootClip").objectReferenceValue = AssetDatabase.LoadAssetAtPath<AudioClip>(AudioAssetBuilder.WeaponShootSfxPath);
            adSer.FindProperty("surgeActivateClip").objectReferenceValue = AssetDatabase.LoadAssetAtPath<AudioClip>(AudioAssetBuilder.SurgeActivateSfxPath);
            adSer.FindProperty("emberNovaClip").objectReferenceValue = AssetDatabase.LoadAssetAtPath<AudioClip>(AudioAssetBuilder.EmberNovaSfxPath);
            adSer.FindProperty("musicVolume").floatValue = 0.58f;
            adSer.FindProperty("bossVoiceVolume").floatValue = 0.95f;
            adSer.FindProperty("sfxVolume").floatValue = 0.65f;
            adSer.ApplyModifiedPropertiesWithoutUndo();

            if (!uiRootGo.TryGetComponent(out ModalScreenController modalController))
            {
                modalController = uiRootGo.AddComponent<ModalScreenController>();
            }

            var mcSer = new SerializedObject(modalController);
            mcSer.FindProperty("uiDocument").objectReferenceValue = uiDoc;
            mcSer.FindProperty("runStateManager").objectReferenceValue = stateManager;
            mcSer.FindProperty("runLifecycleController").objectReferenceValue = lifecycle;
            mcSer.FindProperty("audioDirector").objectReferenceValue = audioDirector;
            mcSer.ApplyModifiedPropertiesWithoutUndo();

            if (!uiRootGo.TryGetComponent(out DraftModalPresenter draftPresenter))
            {
                draftPresenter = uiRootGo.AddComponent<DraftModalPresenter>();
            }

            var dpSer = new SerializedObject(draftPresenter);
            dpSer.FindProperty("uiDocument").objectReferenceValue = uiDoc;
            dpSer.FindProperty("xpDraftService").objectReferenceValue = xpDraft;
            dpSer.FindProperty("runStateManager").objectReferenceValue = stateManager;
            dpSer.FindProperty("inputReader").objectReferenceValue = inputReader;
            dpSer.FindProperty("runLifecycleController").objectReferenceValue = lifecycle;
            dpSer.ApplyModifiedPropertiesWithoutUndo();

            if (!uiRootGo.TryGetComponent(out EndRunPresenter endRunPresenter))
            {
                endRunPresenter = uiRootGo.AddComponent<EndRunPresenter>();
            }

            var erSer = new SerializedObject(endRunPresenter);
            erSer.FindProperty("uiDocument").objectReferenceValue = uiDoc;
            erSer.FindProperty("runStateManager").objectReferenceValue = stateManager;
            erSer.FindProperty("runLifecycleController").objectReferenceValue = lifecycle;
            erSer.FindProperty("xpDraftService").objectReferenceValue = xpDraft;
            erSer.FindProperty("surgeController").objectReferenceValue = surge;
            erSer.FindProperty("autoWeaponManager").objectReferenceValue = weaponManager;
            erSer.FindProperty("waveDirector").objectReferenceValue = waveDirector;
            erSer.ApplyModifiedPropertiesWithoutUndo();

            if (!uiRootGo.TryGetComponent(out ArenaMoodController arenaMood))
            {
                arenaMood = uiRootGo.AddComponent<ArenaMoodController>();
            }

            Camera mainCam = cameraFollow != null ? cameraFollow.GetComponent<Camera>() : Camera.main;
            GameObject floorObj = GameObject.Find("GraveyardFloor");
            SpriteRenderer floorSr = floorObj != null ? floorObj.GetComponent<SpriteRenderer>() : null;
            GameObject decorObj = GameObject.Find("EnvironmentDecor");
            Light2D globalLight = null;
            Light2D[] sceneLights = Object.FindObjectsByType<Light2D>(FindObjectsInactive.Include);
            for (int i = 0; i < sceneLights.Length; i++)
            {
                if (sceneLights[i] != null && sceneLights[i].lightType == Light2D.LightType.Global)
                {
                    globalLight = sceneLights[i];
                    break;
                }
            }

            var amSer = new SerializedObject(arenaMood);
            amSer.FindProperty("targetCamera").objectReferenceValue = mainCam;
            amSer.FindProperty("floorRenderer").objectReferenceValue = floorSr;
            amSer.FindProperty("environmentDecorRoot").objectReferenceValue = decorObj != null ? decorObj.transform : null;
            amSer.FindProperty("globalLight2D").objectReferenceValue = globalLight;
            amSer.FindProperty("runStateManager").objectReferenceValue = stateManager;
            amSer.FindProperty("runLifecycleController").objectReferenceValue = lifecycle;
            amSer.ApplyModifiedPropertiesWithoutUndo();

            if (!uiRootGo.TryGetComponent(out SceneGameplayBootstrapper bootstrapper))
            {
                bootstrapper = uiRootGo.AddComponent<SceneGameplayBootstrapper>();
            }

            var bsSer = new SerializedObject(bootstrapper);
            bsSer.FindProperty("simulationCoordinator").objectReferenceValue = coordinator;
            bsSer.FindProperty("runLifecycleController").objectReferenceValue = lifecycle;
            bsSer.FindProperty("runStateManager").objectReferenceValue = stateManager;
            bsSer.FindProperty("featureFlags").objectReferenceValue = flags;
            bsSer.FindProperty("healthDamageService").objectReferenceValue = healthService;
            bsSer.FindProperty("xpDraftService").objectReferenceValue = xpDraft;
            bsSer.FindProperty("autoWeaponManager").objectReferenceValue = weaponManager;
            bsSer.FindProperty("surgeController").objectReferenceValue = surge;
            bsSer.FindProperty("waveDirector").objectReferenceValue = waveDirector;
            bsSer.FindProperty("enemySteering").objectReferenceValue = steering;
            bsSer.FindProperty("bossTelegraphVisual").objectReferenceValue = teleVisual;
            bsSer.FindProperty("arenaMoodController").objectReferenceValue = arenaMood;
            bsSer.ApplyModifiedPropertiesWithoutUndo();

            EditorUtility.SetDirty(uiRootGo);
            return ValidateSceneLightBudget(scene);
        }

        private static Sprite ConfigureTitleBannerSprite(string assetPath)
        {
            if (!File.Exists(Path.GetFullPath(assetPath)))
            {
                return null;
            }

            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            if (AssetImporter.GetAtPath(assetPath) is TextureImporter importer)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.filterMode = FilterMode.Bilinear;
                importer.mipmapEnabled = false;
                importer.maxTextureSize = 2048;
                importer.textureCompression = TextureImporterCompression.Compressed;
                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
        }

        private static Sprite CreateIconSprite(
            string assetPath,
            int size,
            float pixelsPerUnit,
            Vector4 sliceBorder,
            PixelPainter painter)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };

            try
            {
                var pixels = new Color32[size * size];
                painter(pixels, size, size);
                texture.SetPixels32(pixels);
                texture.Apply(false, false);

                string fullPath = Path.GetFullPath(assetPath);
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
                File.WriteAllBytes(fullPath, texture.EncodeToPNG());
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }

            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            if (AssetImporter.GetAtPath(assetPath) is TextureImporter importer)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.spritePixelsPerUnit = pixelsPerUnit;
                importer.filterMode = FilterMode.Point;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.mipmapEnabled = false;
                importer.alphaIsTransparency = true;
                if (sliceBorder != Vector4.zero)
                {
                    var settings = new TextureImporterSettings();
                    importer.ReadTextureSettings(settings);
                    settings.spriteBorder = sliceBorder;
                    importer.SetTextureSettings(settings);
                }

                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
        }

        private static void PaintChamferedSteelFrame(Color32[] pixels, int w, int h)
        {
            Color32 steel = new Color32(141, 153, 174, 255);    // #8D99AE
            Color32 trim = new Color32(43, 45, 66, 245);        // #2B2D42
            Color32 fill = new Color32(11, 10, 18, 245);        // #0B0A12 @ ~96%
            PaintChamferFramePixels(pixels, w, h, steel, trim, fill, doubleInnerGold: false);
        }

        private static void PaintChamferedGoldFrame(Color32[] pixels, int w, int h)
        {
            Color32 goldOuter = new Color32(255, 209, 102, 255); // #FFD166
            Color32 goldInner = new Color32(255, 243, 176, 255); // #FFF3B0
            Color32 fill = new Color32(24, 21, 38, 250);         // #181526 @ ~98%
            PaintChamferFramePixels(pixels, w, h, goldOuter, goldInner, fill, doubleInnerGold: true);
        }

        private static void PaintChamferFramePixels(
            Color32[] pixels,
            int w,
            int h,
            Color32 outerBorder,
            Color32 innerAccent,
            Color32 fill,
            bool doubleInnerGold)
        {
            const int bevelCut = 3;
            for (int y = 0; y < h; y++)
            {
                int dy = Mathf.Min(y, h - 1 - y);
                for (int x = 0; x < w; x++)
                {
                    int dx = Mathf.Min(x, w - 1 - x);
                    int edgeDist = dx + dy;
                    if (edgeDist < bevelCut)
                    {
                        continue;
                    }

                    bool isOuter = dx == 0 || dy == 0 || edgeDist == bevelCut;
                    bool isGap = dx == 1 || dy == 1 || edgeDist == bevelCut + 1;
                    bool isInner = dx == 2 || dy == 2 || edgeDist == bevelCut + 2;

                    if (isOuter)
                    {
                        pixels[y * w + x] = outerBorder;
                    }
                    else if (doubleInnerGold)
                    {
                        pixels[y * w + x] = isInner ? innerAccent : fill;
                    }
                    else
                    {
                        pixels[y * w + x] = isGap ? innerAccent : fill;
                    }
                }
            }
        }

        private static void PaintCrackedHeart(Color32[] pixels, int w, int h)
        {
            Color32 crimson = new Color32(230, 57, 70, 255); // #E63946
            Color32 crack = new Color32(244, 241, 222, 255); // #F4F1DE
            string[] rows =
            {
                "................",
                "..RRRR....RRRR..",
                ".RRRRRR..RRRRRR.",
                "RRRRRRRRRRRRRRRR",
                "RRRRRRRCRRRRRRRR",
                "RRRRRRCCRRRRRRRR",
                ".RRRRRRCRRRRRRR.",
                "..RRRRCCRRRRRRR.",
                "...RRRRCRRRRRR..",
                "....RRRRCRRRR...",
                ".....RRRCRRR....",
                "......RRCRR.....",
                ".......RCR......",
                "........R.......",
                "................",
                "................"
            };

            PaintCharGrid(pixels, w, h, rows, crimson, crack);
        }

        private static void PaintSurgeFlame(Color32[] pixels, int w, int h)
        {
            Color32 amber = new Color32(255, 179, 71, 255); // #FFB347
            Color32 core = new Color32(255, 243, 176, 255); // #FFF3B0
            string[] rows =
            {
                "................",
                ".......RR.......",
                "......RRRR......",
                ".....RRRRRR.....",
                "....RRRCRRRR....",
                "...RRRRCCRRRR...",
                "...RRRCCCCRRR...",
                "..RRRRCCCCRRRR..",
                "..RRRRCCCCRRRR..",
                "..RRRRCCCCRRRR..",
                "...RRRCCCCRRR...",
                "....RRRCCRRR....",
                ".....RRRRRR.....",
                "......RRRR......",
                "................",
                "................"
            };

            PaintCharGrid(pixels, w, h, rows, amber, core);
        }

        private static void PaintSkullIcon(Color32[] pixels, int w, int h)
        {
            Color32 bone = new Color32(201, 206, 219, 255); // #C9CEDB
            Color32 eye = new Color32(11, 10, 18, 255);     // #0B0A12
            string[] rows =
            {
                "................",
                "....RRRRRRRR....",
                "...RRRRRRRRRR...",
                "..RRRRRRRRRRRR..",
                "..RRRCCRRRCCRR..",
                "..RRRCCRRRCCRR..",
                "..RRRRRRRRRRRR..",
                "..RRRRRCCRRRRR..",
                "...RRRRRRRRRR...",
                "....RRRRRRRR....",
                "....RCRCRCRC....",
                "....RCRCRCRC....",
                ".....RRRRRR.....",
                "................",
                "................",
                "................"
            };

            PaintCharGrid(pixels, w, h, rows, bone, eye);
        }

        private static void PaintCharGrid(Color32[] pixels, int w, int h, string[] rows, Color32 primary, Color32 secondary)
        {
            for (int row = 0; row < h && row < rows.Length; row++)
            {
                int y = h - 1 - row;
                string line = rows[row];
                for (int x = 0; x < w && x < line.Length; x++)
                {
                    if (line[x] == 'R') pixels[y * w + x] = primary;
                    else if (line[x] == 'C') pixels[y * w + x] = secondary;
                }
            }
        }

        private static GameObject FindOrCreateRoot(Scene scene, string rootName)
        {
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                if (roots[i].name == rootName)
                {
                    return roots[i];
                }
            }

            return new GameObject(rootName);
        }

        private static void DisableShowcaseFlag<T>() where T : MonoBehaviour
        {
            T comp = Object.FindAnyObjectByType<T>();
            if (comp == null)
            {
                return;
            }

            var serialized = new SerializedObject(comp);
            SerializedProperty prop = serialized.FindProperty("keepSteadyShowcase");
            if (prop != null)
            {
                prop.boolValue = false;
            }

            SerializedProperty flashProp = serialized.FindProperty("keepSteadyFlash");
            if (flashProp != null)
            {
                flashProp.boolValue = false;
            }

            serialized.ApplyModifiedPropertiesWithoutUndo();

            for (int i = 0; i < comp.transform.childCount; i++)
            {
                comp.transform.GetChild(i).gameObject.SetActive(false);
            }

            EditorUtility.SetDirty(comp.gameObject);
        }

        private static bool ValidateSceneLightBudget(Scene scene)
        {
            int count = 0;
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                count += roots[i].GetComponentsInChildren<Light2D>(includeInactive: true).Length;
            }

            if (count > 2)
            {
                Debug.LogError($"[HudUiAssetBuilder] Light2D budget exceeded in '{scene.path}': {count} > 2.");
                return false;
            }

            return true;
        }

        private static void EnsureFolderExists(string folderPath)
        {
            if (AssetDatabase.IsValidFolder(folderPath))
            {
                return;
            }

            string normalized = folderPath.Replace('\\', '/');
            int slashIndex = normalized.LastIndexOf('/');
            string parent = slashIndex > 0 ? normalized.Substring(0, slashIndex) : "Assets";
            string name = slashIndex > 0 ? normalized.Substring(slashIndex + 1) : normalized;
            if (!AssetDatabase.IsValidFolder(parent))
            {
                EnsureFolderExists(parent);
            }

            AssetDatabase.CreateFolder(parent, name);
        }

        private static void ExitBatchModeOnFailure()
        {
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(1);
            }
        }
    }
}
