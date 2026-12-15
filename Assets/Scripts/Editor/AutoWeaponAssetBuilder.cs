using System.IO;
using LastSpark.Core.Lifecycle;
using LastSpark.Core.Progression;
using LastSpark.Core.Simulation;
using LastSpark.Core.State;
using LastSpark.Feature.Combat;
using LastSpark.Feature.Surge;
using LastSpark.Foundation.Config;
using LastSpark.Foundation.Movement;
using LastSpark.Foundation.Pooling;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace LastSpark.Editor
{
    /// <summary>
    /// Generates the crisp <c>16 PPU</c> <c>Point</c>-filtered pixel-art sprites (<c>8x8–16x16</c>)
    /// for all <c>4</c> auto-weapons in both base Ember (<c>#FFB347</c>/<c>#FFF3B0</c>) and
    /// <c>synergy_empowered</c> Inferno (<c>#E63946</c>) states, creates serialized
    /// <see cref="WeaponConfigSO"/> assets under <c>Assets/Data/Weapons/</c>, and wires
    /// <see cref="AutoWeaponManager"/>, <see cref="PumpkinOrbitRig"/>, and
    /// <see cref="AutoWeaponPreviewShowcase"/> into <c>Assets/Scenes/SampleScene.unity</c> for Story 6-3
    /// (<c>TR-combat-002</c>, <c>ADR-0004</c>) while preserving <c>&lt;= 2</c> <see cref="Light2D"/> scene-wide.
    /// </summary>
    public static class AutoWeaponAssetBuilder
    {
        /// <summary>Directory containing generated auto-weapon pixel-art PNG sprites.</summary>
        public const string WeaponArtDirectory = "Assets/Art/Weapons";

        /// <summary>Directory containing generated <see cref="WeaponConfigSO"/> assets.</summary>
        public const string WeaponDataDirectory = "Assets/Data/Weapons";

        /// <summary>Path to URP 2D Sprite-Unlit-Default shared material.</summary>
        public const string SpriteUnlitMaterialPath =
            "Packages/com.unity.render-pipelines.universal/Runtime/Materials/Sprite-Unlit-Default.mat";

        /// <summary>Target preview scene path updated with Story 6-3 weapon showcase wiring.</summary>
        public const string SampleScenePath = PixelCameraPreviewBuilder.SampleScenePath;

        public const string LanternBoltNormalPath = WeaponArtDirectory + "/LanternBoltNormal.png";
        public const string LanternBoltInfernoPath = WeaponArtDirectory + "/LanternBoltInferno.png";
        public const string PumpkinOrbitNormalPath = WeaponArtDirectory + "/PumpkinOrbitNormal.png";
        public const string PumpkinOrbitInfernoPath = WeaponArtDirectory + "/PumpkinOrbitInferno.png";
        public const string ReaperScytheNormalPath = WeaponArtDirectory + "/ReaperScytheNormal.png";
        public const string ReaperScytheInfernoPath = WeaponArtDirectory + "/ReaperScytheInferno.png";
        public const string EmberNovaNormalPath = WeaponArtDirectory + "/EmberNovaNormal.png";
        public const string EmberNovaInfernoPath = WeaponArtDirectory + "/EmberNovaInferno.png";

        public const string LanternBoltConfigPath = WeaponDataDirectory + "/LanternBoltConfig.asset";
        public const string PumpkinOrbitConfigPath = WeaponDataDirectory + "/PumpkinOrbitConfig.asset";
        public const string ReaperScytheConfigPath = WeaponDataDirectory + "/ReaperScytheConfig.asset";
        public const string EmberNovaConfigPath = WeaponDataDirectory + "/EmberNovaConfig.asset";

        private delegate void PixelPainter(Color32[] pixels, int width, int height, bool inferno);

        /// <summary>
        /// Generates all <c>8</c> weapon pixel sprites, creates the <c>4</c> <see cref="WeaponConfigSO"/>
        /// assets, and wires Story 6-3 components &amp; showcase into <see cref="SampleScenePath"/>.
        /// </summary>
        [MenuItem("LastSpark/Build/Generate Auto-Weapon Sprites & Showcase")]
        public static void Build()
        {
            EnsureFolderExists("Assets/Art");
            EnsureFolderExists(WeaponArtDirectory);
            EnsureFolderExists("Assets/Data");
            EnsureFolderExists(WeaponDataDirectory);

            Material unlitMat = AssetDatabase.LoadAssetAtPath<Material>(SpriteUnlitMaterialPath);

            Sprite boltNormal = CreateSpriteAsset(LanternBoltNormalPath, 12, 8, false, PaintLanternBolt);
            Sprite boltInferno = CreateSpriteAsset(LanternBoltInfernoPath, 12, 8, true, PaintLanternBolt);
            Sprite orbitNormal = CreateSpriteAsset(PumpkinOrbitNormalPath, 12, 12, false, PaintPumpkinOrbit);
            Sprite orbitInferno = CreateSpriteAsset(PumpkinOrbitInfernoPath, 12, 12, true, PaintPumpkinOrbit);
            Sprite scytheNormal = CreateSpriteAsset(ReaperScytheNormalPath, 16, 16, false, PaintReaperScythe);
            Sprite scytheInferno = CreateSpriteAsset(ReaperScytheInfernoPath, 16, 16, true, PaintReaperScythe);
            Sprite novaNormal = CreateSpriteAsset(EmberNovaNormalPath, 16, 16, false, PaintEmberNova);
            Sprite novaInferno = CreateSpriteAsset(EmberNovaInfernoPath, 16, 16, true, PaintEmberNova);

            if (unlitMat == null ||
                boltNormal == null || boltInferno == null ||
                orbitNormal == null || orbitInferno == null ||
                scytheNormal == null || scytheInferno == null ||
                novaNormal == null || novaInferno == null)
            {
                Debug.LogError("[AutoWeaponAssetBuilder] Shared Sprite-Unlit-Default material or weapon sprites failed to import.");
                ExitBatchModeOnFailure();
                return;
            }

            WeaponConfigSO boltCfg = UpsertWeaponConfig(
                LanternBoltConfigPath,
                WeaponConfigSO.LanternBoltId,
                "Lantern Bolt",
                WeaponKind.LanternBolt,
                isVerticalSlice: false,
                baseCooldown: 1.10f,
                tier1Damage: 13.0f,
                knockback: 0.0f,
                lv1Desc: "Fires 1 bolt at the nearest enemy in 10u.",
                lv2Desc: "Fires 2 focused bolts (-15% CD).",
                lv3Desc: "Awakening: 3 piercing bolts + 1 split bolt.",
                normalSprite: boltNormal,
                empoweredSprite: boltInferno,
                sharedMaterial: unlitMat,
                baseTrailWidth: 0.14f,
                empoweredTrailWidth: 0.24f,
                trailTime: 0.18f,
                sortingOrder: 7);

            WeaponConfigSO orbitCfg = UpsertWeaponConfig(
                PumpkinOrbitConfigPath,
                WeaponConfigSO.PumpkinOrbitId,
                "Pumpkin Orbit",
                WeaponKind.PumpkinOrbit,
                isVerticalSlice: false,
                baseCooldown: 0.70f,
                tier1Damage: 9.0f,
                knockback: 0.0f,
                lv1Desc: "2 orbiting pumpkins (2.2u radius, 0.70s hit-CD).",
                lv2Desc: "3 orbiting pumpkins.",
                lv3Desc: "Awakening: 4 pumpkins, +35% spin, 2.7u radius.",
                normalSprite: orbitNormal,
                empoweredSprite: orbitInferno,
                sharedMaterial: unlitMat,
                baseTrailWidth: 0.12f,
                empoweredTrailWidth: 0.22f,
                trailTime: 0.22f,
                sortingOrder: 8);

            WeaponConfigSO scytheCfg = UpsertWeaponConfig(
                ReaperScytheConfigPath,
                WeaponConfigSO.ReaperScytheId,
                "Reaper Scythe",
                WeaponKind.ReaperScythe,
                isVerticalSlice: true,
                baseCooldown: 1.95f,
                tier1Damage: 20.0f,
                knockback: 0.15f,
                lv1Desc: "Throws 1 piercing scythe along facing direction.",
                lv2Desc: "+25% range & scythe size (-15% CD).",
                lv3Desc: "Awakening: Boomerang return tracks player position.",
                normalSprite: scytheNormal,
                empoweredSprite: scytheInferno,
                sharedMaterial: unlitMat,
                baseTrailWidth: 0.20f,
                empoweredTrailWidth: 0.34f,
                trailTime: 0.22f,
                sortingOrder: 7);

            WeaponConfigSO novaCfg = UpsertWeaponConfig(
                EmberNovaConfigPath,
                WeaponConfigSO.EmberNovaId,
                "Ember Nova",
                WeaponKind.EmberNova,
                isVerticalSlice: true,
                baseCooldown: 3.60f,
                tier1Damage: 17.0f,
                knockback: 0.22f,
                lv1Desc: "Radial 3.2u fire wave with 0.22u knockback.",
                lv2Desc: "Expands wave radius to 4.0u (-15% CD).",
                lv3Desc: "Awakening: Double pulse wave every cast.",
                normalSprite: novaNormal,
                empoweredSprite: novaInferno,
                sharedMaterial: unlitMat,
                baseTrailWidth: 0.14f,
                empoweredTrailWidth: 0.24f,
                trailTime: 0.18f,
                sortingOrder: 6);

            if (!File.Exists(Path.GetFullPath(SampleScenePath)))
            {
                SurgeVfxAssetBuilder.Build();
            }

            Scene scene = EditorSceneManager.OpenScene(SampleScenePath, OpenSceneMode.Single);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                Debug.LogError($"[AutoWeaponAssetBuilder] Failed to open '{SampleScenePath}'.");
                ExitBatchModeOnFailure();
                return;
            }

            if (!WireWeaponsIntoSampleScene(
                scene,
                boltCfg,
                orbitCfg,
                scytheCfg,
                novaCfg,
                orbitNormal,
                orbitInferno,
                unlitMat))
            {
                ExitBatchModeOnFailure();
                return;
            }

            if (!EditorSceneManager.SaveScene(scene, SampleScenePath))
            {
                Debug.LogError($"[AutoWeaponAssetBuilder] Failed to save '{SampleScenePath}'.");
                ExitBatchModeOnFailure();
                return;
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log(
                $"[AutoWeaponAssetBuilder] Generated 8 weapon sprites in '{WeaponArtDirectory}', " +
                $"4 WeaponConfigSO assets in '{WeaponDataDirectory}', and wired Story 6-3 showcase in '{SampleScenePath}'.");
        }

        private static Sprite CreateSpriteAsset(
            string assetPath,
            int width,
            int height,
            bool inferno,
            PixelPainter painter)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };

            try
            {
                var pixels = new Color32[width * height];
                painter(pixels, width, height, inferno);
                texture.SetPixels32(pixels);
                texture.Apply(updateMipmaps: false, makeNoLongerReadable: false);

                byte[] pngBytes = texture.EncodeToPNG();
                string fullPath = Path.GetFullPath(assetPath);
                string dir = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                File.WriteAllBytes(fullPath, pngBytes);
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
                importer.spritePixelsPerUnit = PixelCameraFollow.DefaultPixelsPerUnit;
                importer.filterMode = FilterMode.Point;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.mipmapEnabled = false;
                importer.alphaIsTransparency = true;
                importer.wrapMode = TextureWrapMode.Clamp;

                var settings = new TextureImporterSettings();
                importer.ReadTextureSettings(settings);
                settings.spriteMeshType = SpriteMeshType.FullRect;
                settings.spriteAlignment = (int)SpriteAlignment.Center;
                importer.SetTextureSettings(settings);

                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
        }

        private static void PaintLanternBolt(Color32[] pixels, int width, int height, bool inferno)
        {
            Color32 core = new Color32(255, 243, 176, 255); // #FFF3B0
            Color32 body = inferno
                ? new Color32(230, 57, 70, 255)             // #E63946
                : new Color32(255, 179, 71, 255);           // #FFB347
            Color32 rim = inferno
                ? new Color32(150, 20, 32, 255)
                : new Color32(30, 32, 48, 255);

            float cy = (height - 1) * 0.5f; // 3.5 for 8px tall
            for (int y = 0; y < height; y++)
            {
                float dy = Mathf.Abs(y - cy);
                for (int x = 0; x < width; x++)
                {
                    // Tapered right-pointing arrowhead bolt silhouette
                    float nx = x / (float)(width - 1);
                    float maxHalfHeight = nx < 0.25f ? 1.5f + nx * 6.0f : (1.0f - nx) * 4.4f;
                    if (dy <= maxHalfHeight)
                    {
                        if (dy <= maxHalfHeight * 0.42f && x >= 3 && x <= width - 3)
                        {
                            pixels[(y * width) + x] = core;
                        }
                        else if (dy >= maxHalfHeight - 0.85f && x >= 1)
                        {
                            pixels[(y * width) + x] = rim;
                        }
                        else
                        {
                            pixels[(y * width) + x] = body;
                        }
                    }
                }
            }
        }

        private static void PaintPumpkinOrbit(Color32[] pixels, int width, int height, bool inferno)
        {
            Color32 glow = new Color32(255, 243, 176, 255); // #FFF3B0
            Color32 shell = inferno
                ? new Color32(230, 57, 70, 255)             // #E63946
                : new Color32(255, 179, 71, 255);           // #FFB347
            Color32 outline = new Color32(18, 22, 34, 255);
            Color32 stem = inferno
                ? new Color32(255, 179, 71, 255)
                : new Color32(95, 160, 72, 255);

            float cx = (width - 1) * 0.5f; // 5.5
            float cy = (height - 1) * 0.5f; // 5.5

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    // Top stem
                    if (y >= height - 2 && Mathf.Abs(x - cx) <= 1.0f)
                    {
                        pixels[(y * width) + x] = stem;
                        continue;
                    }

                    float dx = (x - cx) / 4.8f;
                    float dy = (y - (cy - 0.5f)) / 4.2f;
                    float r = Mathf.Sqrt((dx * dx) + (dy * dy));
                    if (r <= 1.02f)
                    {
                        if (r >= 0.84f)
                        {
                            pixels[(y * width) + x] = outline;
                        }
                        else if ((y == 6 && (x == 4 || x == 7)) || (y == 3 && x >= 4 && x <= 7))
                        {
                            pixels[(y * width) + x] = glow;
                        }
                        else
                        {
                            pixels[(y * width) + x] = shell;
                        }
                    }
                }
            }
        }

        private static void PaintReaperScythe(Color32[] pixels, int width, int height, bool inferno)
        {
            Color32 edge = new Color32(255, 243, 176, 255); // #FFF3B0
            Color32 blade = inferno
                ? new Color32(230, 57, 70, 255)             // #E63946
                : new Color32(255, 179, 71, 255);           // #FFB347
            Color32 outline = new Color32(18, 22, 34, 255);

            float cx = (width - 1) * 0.5f; // 7.5
            float cy = (height - 1) * 0.5f; // 7.5

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    // Crescent C facing right (+X): outside inner-left shifted circle, inside main circle
                    float dxOuter = x - (cx - 0.4f);
                    float dy = y - cy;
                    float rOuter = Mathf.Sqrt((dxOuter * dxOuter) + (dy * dy));

                    float dxInner = x - (cx - 3.6f);
                    float rInner = Mathf.Sqrt((dxInner * dxInner) + (dy * dy));

                    if (rOuter <= 6.8f && rInner >= 5.2f && x >= 3)
                    {
                        if (rOuter >= 6.0f)
                        {
                            pixels[(y * width) + x] = edge;
                        }
                        else if (rInner <= 5.9f)
                        {
                            pixels[(y * width) + x] = outline;
                        }
                        else
                        {
                            pixels[(y * width) + x] = blade;
                        }
                    }
                }
            }
        }

        private static void PaintEmberNova(Color32[] pixels, int width, int height, bool inferno)
        {
            Color32 core = new Color32(255, 243, 176, 255); // #FFF3B0
            Color32 ring = inferno
                ? new Color32(230, 57, 70, 255)             // #E63946
                : new Color32(255, 179, 71, 255);           // #FFB347

            float cx = (width - 1) * 0.5f; // 7.5
            float cy = (height - 1) * 0.5f; // 7.5
            int spikeCount = inferno ? 12 : 8;

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    float dx = x - cx;
                    float dy = y - cy;
                    float radius = Mathf.Sqrt((dx * dx) + (dy * dy));
                    float angle = Mathf.Atan2(dy, dx);
                    float spike = 0.7f * Mathf.Abs(Mathf.Sin(angle * spikeCount * 0.5f));
                    float innerR = inferno ? 4.3f : 4.7f;
                    float outerR = (inferno ? 6.9f : 6.4f) + spike;

                    if (radius >= innerR && radius <= outerR)
                    {
                        pixels[(y * width) + x] = radius <= innerR + 1.0f ? core : ring;
                    }
                }
            }
        }

        private static WeaponConfigSO UpsertWeaponConfig(
            string assetPath,
            string weaponId,
            string displayName,
            WeaponKind kind,
            bool isVerticalSlice,
            float baseCooldown,
            float tier1Damage,
            float knockback,
            string lv1Desc,
            string lv2Desc,
            string lv3Desc,
            Sprite normalSprite,
            Sprite empoweredSprite,
            Material sharedMaterial,
            float baseTrailWidth,
            float empoweredTrailWidth,
            float trailTime,
            int sortingOrder)
        {
            WeaponConfigSO cfg = AssetDatabase.LoadAssetAtPath<WeaponConfigSO>(assetPath);
            if (cfg == null)
            {
                cfg = ScriptableObject.CreateInstance<WeaponConfigSO>();
                AssetDatabase.CreateAsset(cfg, assetPath);
            }

            var serialized = new SerializedObject(cfg);
            serialized.FindProperty("weaponId").stringValue = weaponId;
            serialized.FindProperty("displayName").stringValue = displayName;
            serialized.FindProperty("weaponKind").enumValueIndex = (int)kind;
            serialized.FindProperty("isVerticalSlice").boolValue = isVerticalSlice;
            serialized.FindProperty("maxLevel").intValue = WeaponConfigSO.DefaultMaxLevel;
            serialized.FindProperty("baseCooldown").floatValue = baseCooldown;
            serialized.FindProperty("level1CdReduction").floatValue = WeaponConfigSO.DefaultLevel1CdReduction;
            serialized.FindProperty("level2CdReduction").floatValue = WeaponConfigSO.DefaultLevel2CdReduction;
            serialized.FindProperty("level3CdReduction").floatValue = WeaponConfigSO.DefaultLevel3CdReduction;
            serialized.FindProperty("tier1Damage").floatValue = tier1Damage;
            serialized.FindProperty("perLevelDamageScale").floatValue = WeaponConfigSO.DefaultPerLevelDamageScale;
            serialized.FindProperty("targetingRange").floatValue = WeaponConfigSO.DefaultTargetingRange;
            serialized.FindProperty("elitePriorityRange").floatValue = WeaponConfigSO.DefaultElitePriorityRange;
            serialized.FindProperty("orbitRadius").floatValue = WeaponConfigSO.DefaultOrbitRadius;
            serialized.FindProperty("empoweredOrbitRadius").floatValue = WeaponConfigSO.DefaultEmpoweredOrbitRadius;
            serialized.FindProperty("knockbackDistance").floatValue = knockback;
            serialized.FindProperty("level1Description").stringValue = lv1Desc;
            serialized.FindProperty("level2Description").stringValue = lv2Desc;
            serialized.FindProperty("level3Description").stringValue = lv3Desc;
            serialized.FindProperty("normalProjectileSprite").objectReferenceValue = normalSprite;
            serialized.FindProperty("empoweredProjectileSprite").objectReferenceValue = empoweredSprite;
            serialized.FindProperty("sharedUnlitMaterial").objectReferenceValue = sharedMaterial;
            serialized.FindProperty("baseTrailWidth").floatValue = baseTrailWidth;
            serialized.FindProperty("empoweredTrailWidth").floatValue = empoweredTrailWidth;
            serialized.FindProperty("trailTimeSeconds").floatValue = trailTime;
            serialized.FindProperty("sortingOrder").intValue = sortingOrder;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            EditorUtility.SetDirty(cfg);
            return cfg;
        }

        private static bool WireWeaponsIntoSampleScene(
            Scene scene,
            WeaponConfigSO boltCfg,
            WeaponConfigSO orbitCfg,
            WeaponConfigSO scytheCfg,
            WeaponConfigSO novaCfg,
            Sprite orbitNormal,
            Sprite orbitInferno,
            Material unlitMat)
        {
            PlayerMovement playerMovement = Object.FindAnyObjectByType<PlayerMovement>();
            if (playerMovement == null)
            {
                Debug.LogError($"[AutoWeaponAssetBuilder] PlayerMovement not found in '{SampleScenePath}'.");
                return false;
            }

            if (!ValidateSceneLightBudget(scene))
            {
                return false;
            }

            GameObject playerGo = playerMovement.gameObject;
            Transform orbitChild = playerGo.transform.Find("PumpkinOrbitRig");
            GameObject orbitGo = orbitChild != null ? orbitChild.gameObject : new GameObject("PumpkinOrbitRig");
            if (orbitChild == null)
            {
                orbitGo.transform.SetParent(playerGo.transform, false);
            }

            if (!orbitGo.TryGetComponent(out PumpkinOrbitRig orbitRig))
            {
                orbitRig = orbitGo.AddComponent<PumpkinOrbitRig>();
            }

            var orbitSerialized = new SerializedObject(orbitRig);
            orbitSerialized.FindProperty("normalOrbSprite").objectReferenceValue = orbitNormal;
            orbitSerialized.FindProperty("empoweredOrbSprite").objectReferenceValue = orbitInferno;
            orbitSerialized.FindProperty("sharedUnlitMaterial").objectReferenceValue = unlitMat;
            orbitSerialized.ApplyModifiedPropertiesWithoutUndo();
            orbitRig.EnsureOrbsCreated();
            EditorUtility.SetDirty(orbitGo);

            if (!playerGo.TryGetComponent(out AutoWeaponManager weaponManager))
            {
                weaponManager = playerGo.AddComponent<AutoWeaponManager>();
            }

            var wmSerialized = new SerializedObject(weaponManager);
            SerializedProperty weaponsProp = wmSerialized.FindProperty("weaponConfigs");
            weaponsProp.arraySize = 4;
            weaponsProp.GetArrayElementAtIndex(0).objectReferenceValue = boltCfg;
            weaponsProp.GetArrayElementAtIndex(1).objectReferenceValue = orbitCfg;
            weaponsProp.GetArrayElementAtIndex(2).objectReferenceValue = scytheCfg;
            weaponsProp.GetArrayElementAtIndex(3).objectReferenceValue = novaCfg;

            wmSerialized.FindProperty("featureFlags").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<RunFeatureFlags>(XpGemAssetBuilder.FeatureFlagsAssetPath);
            wmSerialized.FindProperty("surgeController").objectReferenceValue =
                playerGo.GetComponent<LastBreathSurgeController>();
            wmSerialized.FindProperty("runLifecycleController").objectReferenceValue =
                Object.FindAnyObjectByType<RunLifecycleController>();
            wmSerialized.FindProperty("poolService").objectReferenceValue =
                Object.FindAnyObjectByType<ObjectPoolService>();
            wmSerialized.FindProperty("simulationCoordinator").objectReferenceValue =
                Object.FindAnyObjectByType<SimulationCoordinator>();
            wmSerialized.FindProperty("runStateManager").objectReferenceValue =
                Object.FindAnyObjectByType<RunStateManager>();
            wmSerialized.FindProperty("playerMovement").objectReferenceValue = playerMovement;
            wmSerialized.FindProperty("playerTransform").objectReferenceValue = playerGo.transform;
            wmSerialized.FindProperty("xpDraftService").objectReferenceValue =
                Object.FindAnyObjectByType<XpDraftService>();
            wmSerialized.FindProperty("arenaBounds").objectReferenceValue =
                Object.FindAnyObjectByType<ArenaBounds>();
            wmSerialized.FindProperty("pumpkinOrbitRig").objectReferenceValue = orbitRig;
            wmSerialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(playerGo);

            GameObject showcaseGo = null;
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                if (roots[i].name == "AutoWeaponPreviewShowcase")
                {
                    showcaseGo = roots[i];
                    break;
                }
            }

            if (showcaseGo == null)
            {
                showcaseGo = new GameObject("AutoWeaponPreviewShowcase");
            }

            showcaseGo.transform.position = Vector3.zero;
            if (!showcaseGo.TryGetComponent(out AutoWeaponPreviewShowcase showcase))
            {
                showcase = showcaseGo.AddComponent<AutoWeaponPreviewShowcase>();
            }

            var showcaseSerialized = new SerializedObject(showcase);
            showcaseSerialized.FindProperty("keepSteadyShowcase").boolValue = true;
            showcaseSerialized.FindProperty("lanternBoltConfig").objectReferenceValue = boltCfg;
            showcaseSerialized.FindProperty("pumpkinOrbitConfig").objectReferenceValue = orbitCfg;
            showcaseSerialized.FindProperty("reaperScytheConfig").objectReferenceValue = scytheCfg;
            showcaseSerialized.FindProperty("emberNovaConfig").objectReferenceValue = novaCfg;
            showcaseSerialized.ApplyModifiedPropertiesWithoutUndo();
            showcase.EnsureShowcaseCreated();
            EditorUtility.SetDirty(showcaseGo);

            return ValidateSceneLightBudget(scene);
        }

        private static bool ValidateSceneLightBudget(Scene scene)
        {
            Light2D[] sceneLights = Object.FindObjectsByType<Light2D>(FindObjectsInactive.Include);
            int pointLights = 0;
            int globalLights = 0;
            int total = 0;

            for (int i = 0; i < sceneLights.Length; i++)
            {
                if (sceneLights[i].gameObject.scene != scene)
                {
                    continue;
                }

                total++;
                if (sceneLights[i].lightType == Light2D.LightType.Point)
                {
                    pointLights++;
                }
                else if (sceneLights[i].lightType == Light2D.LightType.Global)
                {
                    globalLights++;
                }
            }

            if (pointLights > 1 || globalLights > 1 || total > 2)
            {
                Debug.LogError(
                    $"[AutoWeaponAssetBuilder] ADR-0004 Light2D budget exceeded in '{SampleScenePath}': " +
                    $"point={pointLights}, global={globalLights}, total={total}.");
                return false;
            }

            return true;
        }

        private static void EnsureFolderExists(string assetFolderPath)
        {
            if (AssetDatabase.IsValidFolder(assetFolderPath))
            {
                return;
            }

            string[] segments = assetFolderPath.Split('/');
            string current = segments[0];
            for (int i = 1; i < segments.Length; i++)
            {
                string next = current + "/" + segments[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, segments[i]);
                }

                current = next;
            }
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
