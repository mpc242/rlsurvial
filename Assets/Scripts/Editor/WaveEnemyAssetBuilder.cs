using System.IO;
using LastSpark.Core.Health;
using LastSpark.Core.Lifecycle;
using LastSpark.Core.Simulation;
using LastSpark.Core.State;
using LastSpark.Feature.Combat;
using LastSpark.Feature.Surge;
using LastSpark.Feature.WaveAi;
using LastSpark.Foundation.Config;
using LastSpark.Foundation.Events;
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
    /// Generates crisp <c>16 PPU Point</c>-filtered pixel-art silhouettes for all <c>5</c> enemy archetypes
    /// (<c>Bat 16x16</c>, <c>Skeleton 24x24</c>, <c>Pumpkin Ghoul 24x24</c>, <c>Elite 32x32</c> + <c>#9D4EDD</c>
    /// aura, and <c>Boss Lord of Shadows 48x48</c>) plus the dashed <c>#E63946 [!]</c> Boss telegraph sprites,
    /// creates serialized <see cref="EnemyConfigSO"/> assets &amp; <see cref="WaveDirectorConfigSO"/>, and wires
    /// <see cref="WaveDirector"/>, <see cref="EnemySteering2D"/>, <see cref="BossTelegraphVisual"/>, and
    /// <see cref="WaveEnemyPreviewShowcase"/> into <c>SampleScene.unity</c> for Story 7-3
    /// (<c>TR-wave-ai-002</c>, <c>ADR-0004</c>) while enforcing <c>&lt;= 2</c> <see cref="Light2D"/> scene-wide.
    /// </summary>
    public static class WaveEnemyAssetBuilder
    {
        public const string EnemyArtDirectory = "Assets/Art/Enemies";
        public const string VfxArtDirectory = "Assets/Art/Vfx";
        public const string EnemyDataDirectory = "Assets/Data/Enemies";
        public const string SampleScenePath = PixelCameraPreviewBuilder.SampleScenePath;

        public const string SpriteLitMaterialPath =
            "Packages/com.unity.render-pipelines.universal/Runtime/Materials/Sprite-Lit-Default.mat";
        public const string SpriteUnlitMaterialPath =
            "Packages/com.unity.render-pipelines.universal/Runtime/Materials/Sprite-Unlit-Default.mat";

        public const string BatSpritePath = EnemyArtDirectory + "/BatEnemy.png";
        public const string SkeletonSpritePath = EnemyArtDirectory + "/SkeletonEnemy.png";
        public const string PumpkinGhoulSpritePath = EnemyArtDirectory + "/PumpkinGhoulEnemy.png";
        public const string EliteSpritePath = EnemyArtDirectory + "/ElitePumpkinLordEnemy.png";
        public const string EliteAuraSpritePath = EnemyArtDirectory + "/ElitePurpleAura.png";
        public const string BossSpritePath = EnemyArtDirectory + "/BossLordOfShadowsEnemy.png";
        public const string BossTelegraphRingPath = VfxArtDirectory + "/BossTelegraphRing.png";
        public const string BossTelegraphAlertPath = VfxArtDirectory + "/BossTelegraphAlert.png";

        public const string BatConfigPath = EnemyDataDirectory + "/BatConfig.asset";
        public const string SkeletonConfigPath = EnemyDataDirectory + "/SkeletonConfig.asset";
        public const string PumpkinGhoulConfigPath = EnemyDataDirectory + "/PumpkinGhoulConfig.asset";
        public const string EliteConfigPath = EnemyDataDirectory + "/ElitePumpkinLordConfig.asset";
        public const string BossConfigPath = EnemyDataDirectory + "/BossLordOfShadowsConfig.asset";
        public const string WaveDirectorConfigPath = "Assets/Data/WaveDirectorConfigSO.asset";

        private delegate void PixelPainter(Color32[] pixels, int width, int height);

        [MenuItem("LastSpark/Build/Generate Wave Enemy Sprites & Showcase")]
        public static void Build()
        {
            EnsureFolderExists("Assets/Art");
            EnsureFolderExists(EnemyArtDirectory);
            EnsureFolderExists(VfxArtDirectory);
            EnsureFolderExists("Assets/Data");
            EnsureFolderExists(EnemyDataDirectory);

            Material litMat = AssetDatabase.LoadAssetAtPath<Material>(SpriteLitMaterialPath);
            Material unlitMat = AssetDatabase.LoadAssetAtPath<Material>(SpriteUnlitMaterialPath);

            Sprite batSprite = CreateSpriteAsset(BatSpritePath, 16, 16, PaintBat);
            Sprite skeletonSprite = CreateSpriteAsset(SkeletonSpritePath, 24, 24, PaintSkeleton);
            Sprite pumpkinSprite = CreateSpriteAsset(PumpkinGhoulSpritePath, 24, 24, PaintPumpkinGhoul);
            Sprite eliteSprite = CreateSpriteAsset(EliteSpritePath, 32, 32, PaintElite);
            Sprite eliteAuraSprite = CreateSpriteAsset(EliteAuraSpritePath, 32, 32, PaintEliteAura);
            Sprite bossSprite = CreateSpriteAsset(BossSpritePath, 48, 48, PaintBoss);
            Sprite telegraphRingSprite = CreateSpriteAsset(BossTelegraphRingPath, 64, 64, PaintBossTelegraphRing);
            Sprite telegraphAlertSprite = CreateSpriteAsset(BossTelegraphAlertPath, 24, 24, PaintBossTelegraphAlert);

            if (litMat == null || unlitMat == null ||
                batSprite == null || skeletonSprite == null || pumpkinSprite == null ||
                eliteSprite == null || eliteAuraSprite == null || bossSprite == null ||
                telegraphRingSprite == null || telegraphAlertSprite == null)
            {
                Debug.LogError("[WaveEnemyAssetBuilder] Failed to import shared URP materials or enemy/telegraph sprites.");
                ExitBatchModeOnFailure();
                return;
            }

            EnemyConfigSO batCfg = UpsertEnemyConfig(
                BatConfigPath, EnemyType.Bat, 28f, 5.0f, 14, 2, false, batSprite, litMat, null, null);
            EnemyConfigSO skeletonCfg = UpsertEnemyConfig(
                SkeletonConfigPath, EnemyType.Skeleton, 60f, 3.8f, 18, 4, false, skeletonSprite, litMat, null, null);
            EnemyConfigSO pumpkinCfg = UpsertEnemyConfig(
                PumpkinGhoulConfigPath, EnemyType.PumpkinGhoul, 145f, 2.85f, 24, 8, false, pumpkinSprite, litMat, null, null);
            EnemyConfigSO eliteCfg = UpsertEnemyConfig(
                EliteConfigPath, EnemyType.ElitePumpkinLord, 480f, 4.0f, 30, 25, true, eliteSprite, litMat, eliteAuraSprite, unlitMat);
            EnemyConfigSO bossCfg = UpsertEnemyConfig(
                BossConfigPath, EnemyType.LordOfShadows, 4500f, 3.8f, 45, 100, true, bossSprite, litMat, null, null);

            WaveDirectorConfigSO waveDirCfg = UpsertWaveDirectorConfig(
                WaveDirectorConfigPath, batCfg, skeletonCfg, pumpkinCfg, eliteCfg, bossCfg);

            if (!File.Exists(Path.GetFullPath(SampleScenePath)))
            {
                AutoWeaponAssetBuilder.Build();
            }

            Scene scene = EditorSceneManager.OpenScene(SampleScenePath, OpenSceneMode.Single);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                Debug.LogError($"[WaveEnemyAssetBuilder] Failed to open '{SampleScenePath}'.");
                ExitBatchModeOnFailure();
                return;
            }

            if (!WireWaveShowcaseIntoScene(
                scene,
                waveDirCfg,
                batCfg,
                skeletonCfg,
                pumpkinCfg,
                eliteCfg,
                bossCfg,
                telegraphRingSprite,
                telegraphAlertSprite,
                unlitMat))
            {
                ExitBatchModeOnFailure();
                return;
            }

            if (!EditorSceneManager.SaveScene(scene, SampleScenePath))
            {
                Debug.LogError($"[WaveEnemyAssetBuilder] Failed to save '{SampleScenePath}'.");
                ExitBatchModeOnFailure();
                return;
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log(
                $"[WaveEnemyAssetBuilder] Built 8 enemy/telegraph sprites, 5 EnemyConfigSO assets, '{WaveDirectorConfigPath}', and wired Story 7-3 showcase into '{SampleScenePath}'.");
        }

        private static Sprite CreateSpriteAsset(string assetPath, int width, int height, PixelPainter painter)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };

            try
            {
                var pixels = new Color32[width * height];
                painter(pixels, width, height);
                texture.SetPixels32(pixels);
                texture.Apply(updateMipmaps: false, makeNoLongerReadable: false);

                string fullPath = Path.GetFullPath(assetPath);
                string dir = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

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

        private static void PaintBat(Color32[] pixels, int w, int h)
        {
            Color32 outline = new Color32(14, 13, 23, 255);    // #0E0D17
            Color32 wingFill = new Color32(56, 48, 86, 255);   // crisp dark violet-slate over #1E2030
            Color32 earAccent = new Color32(92, 76, 138, 255);
            Color32 eye = new Color32(230, 57, 70, 255);       // #E63946

            // Wide V/W spread silhouette spanning x=1..14 (14/16 = 87.5% > 80%)
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int dx = Mathf.Abs(x * 2 - (w - 1)); // half-pixel symmetry across 16px (dx=1,3,5,7,9,11,13,15)
                    bool inBody = dx <= 3 && y >= 5 && y <= 11;
                    bool inEars = (dx == 3) && (y == 12 || y == 13);
                    bool inWings = false;
                    if (dx >= 4 && dx <= 14)
                    {
                        float wingYTop = 12f - (dx - 4) * 0.28f;
                        float wingYBot = (dx <= 8) ? 6f : (dx <= 11 ? 7f : 8f);
                        if (y <= wingYTop && y >= wingYBot)
                        {
                            inWings = true;
                        }
                    }

                    if (inBody || inEars || inWings)
                    {
                        SetPixel(pixels, w, h, x, y, inEars ? earAccent : wingFill);
                    }
                }
            }

            AddOutline(pixels, w, h, outline);
            SetPixel(pixels, w, h, 6, 8, eye);
            SetPixel(pixels, w, h, 9, 8, eye);
        }

        private static void PaintSkeleton(Color32[] pixels, int w, int h)
        {
            Color32 outline = new Color32(14, 13, 23, 255);    // #0E0D17
            Color32 bone = new Color32(201, 206, 219, 255);    // #C9CEDB
            Color32 boneShade = new Color32(138, 146, 168, 255);

            // Cranium top (distinct separated head above narrow neck)
            FillEllipse(pixels, w, h, 11.5f, 17.5f, 4.4f, 3.8f, bone);
            // Jaw
            FillRect(pixels, w, h, 9, 13, 14, 15, bone);
            // Narrow neck stem
            FillRect(pixels, w, h, 11, 11, 12, 12, boneShade);
            // Spine + ribs
            FillRect(pixels, w, h, 11, 5, 12, 10, bone);
            FillRect(pixels, w, h, 8, 9, 15, 10, bone);
            FillRect(pixels, w, h, 9, 7, 14, 8, boneShade);
            // Arms & legs
            FillRect(pixels, w, h, 6, 6, 7, 10, boneShade);
            FillRect(pixels, w, h, 16, 6, 17, 10, boneShade);
            FillRect(pixels, w, h, 9, 2, 10, 5, bone);
            FillRect(pixels, w, h, 13, 2, 14, 5, bone);

            AddOutline(pixels, w, h, outline);

            // Hollow dark eye sockets + nasal cavity
            FillRect(pixels, w, h, 9, 16, 10, 17, outline);
            FillRect(pixels, w, h, 13, 16, 14, 17, outline);
            SetPixel(pixels, w, h, 11, 14, outline);
            SetPixel(pixels, w, h, 12, 14, outline);
        }

        private static void PaintPumpkinGhoul(Color32[] pixels, int w, int h)
        {
            Color32 outline = new Color32(14, 13, 23, 255);    // #0E0D17
            Color32 pumpkin = new Color32(158, 66, 35, 255);   // #9E4223 muted rust-orange (never #FFB347)
            Color32 rib = new Color32(108, 42, 22, 255);
            Color32 stem = new Color32(74, 102, 54, 255);
            Color32 eyeViolet = new Color32(157, 78, 221, 255); // #9D4EDD

            // Wide squat gourd body (18px wide x 13px tall)
            FillEllipse(pixels, w, h, 11.5f, 9.0f, 8.8f, 6.2f, pumpkin);

            // Vertical gourd rib shading
            for (int y = 4; y <= 14; y++)
            {
                if (pixels[y * w + 8].a > 0) pixels[y * w + 8] = rib;
                if (pixels[y * w + 15].a > 0) pixels[y * w + 15] = rib;
            }

            // Twisted stem on top
            FillRect(pixels, w, h, 11, 15, 12, 18, stem);
            FillRect(pixels, w, h, 12, 18, 14, 19, stem);
            SetPixel(pixels, w, h, 14, 17, stem);

            AddOutline(pixels, w, h, outline);

            // Menacing glowing #9D4EDD eyes + jagged mouth
            FillRect(pixels, w, h, 7, 10, 9, 11, eyeViolet);
            FillRect(pixels, w, h, 14, 10, 16, 11, eyeViolet);
            FillRect(pixels, w, h, 8, 6, 15, 7, outline);
            SetPixel(pixels, w, h, 9, 7, eyeViolet);
            SetPixel(pixels, w, h, 14, 7, eyeViolet);
        }

        private static void PaintElite(Color32[] pixels, int w, int h)
        {
            Color32 outline = new Color32(14, 13, 23, 255);     // #0E0D17
            Color32 cloak = new Color32(62, 34, 96, 255);       // royal dark purple
            Color32 pumpkin = new Color32(158, 66, 35, 255);    // #9E4223
            Color32 crown = new Color32(224, 170, 255, 255);    // #E0AAFF bright crown highlight
            Color32 eyeGlow = new Color32(224, 170, 255, 255);  // #E0AAFF

            // Broad armored shoulders / cape
            FillEllipse(pixels, w, h, 15.5f, 9.0f, 11.5f, 6.8f, cloak);
            // Large pumpkin head
            FillEllipse(pixels, w, h, 15.5f, 18.0f, 8.2f, 6.2f, pumpkin);

            // Distinct 3-spike royal crown on top (y=24..29)
            FillRect(pixels, w, h, 9, 23, 22, 24, crown);
            FillRect(pixels, w, h, 9, 25, 11, 28, crown);  // Left spike
            FillRect(pixels, w, h, 14, 25, 17, 29, crown); // Center tall spike
            FillRect(pixels, w, h, 20, 25, 22, 28, crown); // Right spike

            AddOutline(pixels, w, h, outline);

            FillRect(pixels, w, h, 11, 18, 13, 19, eyeGlow);
            FillRect(pixels, w, h, 18, 18, 20, 19, eyeGlow);
            FillRect(pixels, w, h, 12, 14, 19, 15, outline);
        }

        private static void PaintEliteAura(Color32[] pixels, int w, int h)
        {
            Color32 violet = new Color32(157, 78, 221, 235);  // #9D4EDD
            Color32 accent = new Color32(224, 170, 255, 255); // #E0AAFF

            float cx = (w - 1) * 0.5f;
            float cy = (h - 1) * 0.5f;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float dx = x - cx;
                    float dy = (y - cy) * 1.45f; // compressed vertical oval for ground perspective
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    if (r >= 11.5f && r <= 14.5f)
                    {
                        float angle = Mathf.Atan2(dy, dx);
                        int sector = Mathf.FloorToInt((angle + Mathf.PI) / (Mathf.PI * 0.25f));
                        bool notch = Mathf.Abs(dx) <= 1.5f || Mathf.Abs(y - cy) <= 1.5f;
                        pixels[y * w + x] = notch ? accent : (sector % 2 == 0 ? violet : accent);
                    }
                }
            }
        }

        private static void PaintBoss(Color32[] pixels, int w, int h)
        {
            Color32 outline = new Color32(14, 13, 23, 255);      // #0E0D17
            Color32 cloakBase = new Color32(74, 51, 110, 255);   // #4A336E readable mid-dark shadow violet
            Color32 cloakFold = new Color32(95, 69, 145, 255);   // #5F4591 draped armor fold
            Color32 cloakShade = new Color32(53, 35, 82, 255);   // #352352 internal drape crevice
            Color32 cloakViolet = new Color32(157, 78, 221, 255); // #9D4EDD
            Color32 rimHighlight = new Color32(224, 170, 255, 255); // #E0AAFF
            Color32 eyeCore = new Color32(255, 243, 176, 255);   // #FFF3B0
            Color32 scytheShaft = new Color32(141, 153, 174, 255); // #8D99AE cool steel-bone shaft
            Color32 bladeSpine = new Color32(244, 241, 222, 255);  // #F4F1DE crisp curved spine
            Color32 bladeSteel = new Color32(201, 206, 219, 255);  // #C9CEDB
            Color32 bladeEdge = new Color32(230, 57, 70, 255);     // #E63946

            // Solid inverted-triangle cloak silhouette: wide armored shoulders at y=30..36, tapered hem down to y=4
            for (int y = 4; y <= 36; y++)
            {
                float t = (y - 4f) / 32f;
                float halfSpan = Mathf.Lerp(5.5f, 17.0f, t);
                for (int x = 0; x < w; x++)
                {
                    float dx = Mathf.Abs(x - 20f);
                    if (dx <= halfSpan)
                    {
                        bool isOuterRim = dx >= halfSpan - 2.4f;
                        bool isShoulderTop = y >= 34 && dx >= 6.0f;
                        bool isHemTatter = y <= 7 && (x % 3 == 0);
                        Color32 c;
                        if (isShoulderTop && dx >= halfSpan - 3.5f)
                        {
                            c = rimHighlight;
                        }
                        else if (isOuterRim || isShoulderTop || isHemTatter)
                        {
                            c = cloakViolet;
                        }
                        else if (dx <= 2.2f || Mathf.Abs(dx - 8.5f) <= 1.1f)
                        {
                            c = cloakFold;
                        }
                        else if (dx >= 11.5f)
                        {
                            c = cloakShade;
                        }
                        else
                        {
                            c = cloakBase;
                        }

                        SetPixel(pixels, w, h, x, y, c);
                    }
                }
            }

            // Horned Reaper hood (centered at x=20, y=38..45) with solid violet mass & #E0AAFF crown horns
            FillEllipse(pixels, w, h, 20.0f, 38.0f, 7.5f, 6.2f, cloakBase);
            FillEllipse(pixels, w, h, 20.0f, 39.5f, 5.2f, 4.0f, cloakFold);
            FillRect(pixels, w, h, 13, 41, 16, 46, cloakViolet);
            FillRect(pixels, w, h, 24, 41, 27, 46, cloakViolet);
            FillRect(pixels, w, h, 14, 44, 15, 47, rimHighlight);
            FillRect(pixels, w, h, 25, 44, 26, 47, rimHighlight);

            // Sweeping giant Scythe on right flank (x=28..45)
            for (int y = 6; y <= 41; y++)
            {
                int sx = Mathf.RoundToInt(27f + (y - 6) * 0.24f);
                FillRect(pixels, w, h, sx, y, sx + 2, y, scytheShaft);
                SetPixel(pixels, w, h, sx, y, bladeSteel);
            }

            for (int x = 25; x <= 45; x++)
            {
                float arc = 43f - (x - 32f) * (x - 32f) * 0.082f;
                int topY = Mathf.RoundToInt(arc);
                int botY = Mathf.RoundToInt(arc - (46 - x) * 0.28f - 2.2f);
                for (int y = botY; y <= topY; y++)
                {
                    if (y >= topY - 1)
                    {
                        SetPixel(pixels, w, h, x, y, bladeSpine);
                    }
                    else if (y <= botY + 1 && x >= 33)
                    {
                        SetPixel(pixels, w, h, x, y, bladeEdge);
                    }
                    else
                    {
                        SetPixel(pixels, w, h, x, y, bladeSteel);
                    }
                }
            }

            AddOutline(pixels, w, h, outline);

            // Glowing reaper eyes inside shadow hood
            FillRect(pixels, w, h, 16, 36, 18, 38, rimHighlight);
            FillRect(pixels, w, h, 22, 36, 24, 38, rimHighlight);
            SetPixel(pixels, w, h, 17, 37, eyeCore);
            SetPixel(pixels, w, h, 23, 37, eyeCore);
        }

        private static void PaintBossTelegraphRing(Color32[] pixels, int w, int h)
        {
            Color32 crimson = new Color32(230, 57, 70, 255);    // #E63946
            Color32 highlight = new Color32(255, 243, 176, 220); // #FFF3B0 crisp rim accent

            float cx = (w - 1) * 0.5f;
            float cy = (h - 1) * 0.5f;
            float outerR = 30.5f;
            float innerR = 26.5f;

            // Smooth dashed circular ring (16 clean dashes around circumference — distinct from Surge sawtooth spikes)
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float dx = x - cx;
                    float dy = y - cy;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    if (r >= innerR && r <= outerR)
                    {
                        float angle = Mathf.Atan2(dy, dx);
                        if (angle < 0f) angle += Mathf.PI * 2f;
                        int seg = Mathf.FloorToInt((angle / (Mathf.PI * 2f)) * 32f);
                        if (seg % 2 == 0)
                        {
                            pixels[y * w + x] = (r >= outerR - 1.0f) ? highlight : crimson;
                        }
                    }
                }
            }
        }

        private static void PaintBossTelegraphAlert(Color32[] pixels, int w, int h)
        {
            Color32 darkBacking = new Color32(14, 13, 23, 235); // #0E0D17
            Color32 crimson = new Color32(230, 57, 70, 255);    // #E63946
            Color32 emberCore = new Color32(255, 243, 176, 255); // #FFF3B0

            float cx = (w - 1) * 0.5f;
            float cy = (h - 1) * 0.5f;

            // Diamond warning emblem
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float manhattan = Mathf.Abs(x - cx) + Mathf.Abs(y - cy);
                    if (manhattan <= 10.8f)
                    {
                        pixels[y * w + x] = manhattan >= 8.8f ? crimson : darkBacking;
                    }
                }
            }

            // Crisp centered [!] icon inside diamond
            FillRect(pixels, w, h, 11, 10, 12, 17, emberCore);
            FillRect(pixels, w, h, 11, 6, 12, 7, crimson);
            // Left & right brackets
            FillRect(pixels, w, h, 7, 7, 8, 16, crimson);
            FillRect(pixels, w, h, 15, 7, 16, 16, crimson);
            SetPixel(pixels, w, h, 9, 16, crimson);
            SetPixel(pixels, w, h, 9, 7, crimson);
            SetPixel(pixels, w, h, 14, 16, crimson);
            SetPixel(pixels, w, h, 14, 7, crimson);
        }

        private static void FillRect(Color32[] pixels, int w, int h, int x0, int y0, int x1, int y1, Color32 color)
        {
            for (int y = Mathf.Max(0, y0); y <= Mathf.Min(h - 1, y1); y++)
            {
                for (int x = Mathf.Max(0, x0); x <= Mathf.Min(w - 1, x1); x++)
                {
                    pixels[y * w + x] = color;
                }
            }
        }

        private static void FillEllipse(Color32[] pixels, int w, int h, float cx, float cy, float rx, float ry, Color32 color)
        {
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float nx = (x - cx) / rx;
                    float ny = (y - cy) / ry;
                    if (nx * nx + ny * ny <= 1.0f)
                    {
                        pixels[y * w + x] = color;
                    }
                }
            }
        }

        private static void AddOutline(Color32[] pixels, int w, int h, Color32 outlineColor)
        {
            var copy = new Color32[pixels.Length];
            System.Array.Copy(pixels, copy, pixels.Length);

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    if (copy[y * w + x].a > 0)
                    {
                        continue;
                    }

                    bool touchesOpaque =
                        (x > 0 && copy[y * w + (x - 1)].a > 0) ||
                        (x < w - 1 && copy[y * w + (x + 1)].a > 0) ||
                        (y > 0 && copy[(y - 1) * w + x].a > 0) ||
                        (y < h - 1 && copy[(y + 1) * w + x].a > 0);
                    if (touchesOpaque)
                    {
                        pixels[y * w + x] = outlineColor;
                    }
                }
            }
        }

        private static void SetPixel(Color32[] pixels, int w, int h, int x, int y, Color32 color)
        {
            if (x >= 0 && x < w && y >= 0 && y < h)
            {
                pixels[y * w + x] = color;
            }
        }

        private static EnemyConfigSO UpsertEnemyConfig(
            string assetPath,
            EnemyType enemyType,
            float maxHp,
            float moveSpeed,
            int contactDamage,
            int xpValue,
            bool isPriority,
            Sprite defaultSprite,
            Material defaultMaterial,
            Sprite auraSprite,
            Material auraMaterial)
        {
            EnemyConfigSO cfg = AssetDatabase.LoadAssetAtPath<EnemyConfigSO>(assetPath);
            if (cfg == null)
            {
                cfg = ScriptableObject.CreateInstance<EnemyConfigSO>();
                AssetDatabase.CreateAsset(cfg, assetPath);
            }

            var serialized = new SerializedObject(cfg);
            serialized.FindProperty("enemyType").enumValueIndex = (int)enemyType;
            serialized.FindProperty("maxHp").floatValue = maxHp;
            serialized.FindProperty("moveSpeed").floatValue = moveSpeed;
            serialized.FindProperty("contactDamage").intValue = contactDamage;
            serialized.FindProperty("xpValue").intValue = xpValue;
            serialized.FindProperty("isPriority").boolValue = isPriority;
            serialized.FindProperty("defaultSprite").objectReferenceValue = defaultSprite;
            serialized.FindProperty("defaultMaterial").objectReferenceValue = defaultMaterial;
            serialized.FindProperty("auraSprite").objectReferenceValue = auraSprite;
            serialized.FindProperty("auraMaterial").objectReferenceValue = auraMaterial;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(cfg);
            return cfg;
        }

        private static WaveDirectorConfigSO UpsertWaveDirectorConfig(
            string assetPath,
            EnemyConfigSO batCfg,
            EnemyConfigSO skeletonCfg,
            EnemyConfigSO pumpkinCfg,
            EnemyConfigSO eliteCfg,
            EnemyConfigSO bossCfg)
        {
            WaveDirectorConfigSO cfg = AssetDatabase.LoadAssetAtPath<WaveDirectorConfigSO>(assetPath);
            if (cfg == null)
            {
                cfg = ScriptableObject.CreateInstance<WaveDirectorConfigSO>();
                AssetDatabase.CreateAsset(cfg, assetPath);
            }

            var serialized = new SerializedObject(cfg);
            serialized.FindProperty("baseSpawnInterval").floatValue = 1.15f;
            serialized.FindProperty("spawnAccelRate").floatValue = 0.25f;
            serialized.FindProperty("minSpawnInterval").floatValue = 0.22f;
            serialized.FindProperty("hpGrowthPerMinute").floatValue = 0.22f;
            serialized.FindProperty("batConfig").objectReferenceValue = batCfg;
            serialized.FindProperty("skeletonConfig").objectReferenceValue = skeletonCfg;
            serialized.FindProperty("pumpkinGhoulConfig").objectReferenceValue = pumpkinCfg;
            serialized.FindProperty("eliteConfig").objectReferenceValue = eliteCfg;
            serialized.FindProperty("bossConfig").objectReferenceValue = bossCfg;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(cfg);
            return cfg;
        }

        private static bool WireWaveShowcaseIntoScene(
            Scene scene,
            WaveDirectorConfigSO waveDirCfg,
            EnemyConfigSO batCfg,
            EnemyConfigSO skeletonCfg,
            EnemyConfigSO pumpkinCfg,
            EnemyConfigSO eliteCfg,
            EnemyConfigSO bossCfg,
            Sprite telegraphRingSprite,
            Sprite telegraphAlertSprite,
            Material unlitMat)
        {
            PlayerMovement playerMovement = Object.FindAnyObjectByType<PlayerMovement>();
            if (playerMovement == null)
            {
                Debug.LogError($"[WaveEnemyAssetBuilder] PlayerMovement not found in '{SampleScenePath}'.");
                return false;
            }

            if (!ValidateSceneLightBudget(scene))
            {
                return false;
            }

            DisableShowcaseFlag<HitFlashPreviewShowcase>(scene);
            DisableShowcaseFlag<AutoWeaponPreviewShowcase>(scene);
            SetShowcaseFlag<SurgePreviewShowcase>(scene, true);

            RunFeatureFlags flags = AssetDatabase.LoadAssetAtPath<RunFeatureFlags>(XpGemAssetBuilder.FeatureFlagsAssetPath);
            ObjectPoolService poolService = Object.FindAnyObjectByType<ObjectPoolService>();
            SimulationCoordinator coordinator = Object.FindAnyObjectByType<SimulationCoordinator>();
            RunStateManager stateManager = Object.FindAnyObjectByType<RunStateManager>();
            RunLifecycleController lifecycle = Object.FindAnyObjectByType<RunLifecycleController>();
            ArenaBounds arenaBounds = Object.FindAnyObjectByType<ArenaBounds>();
            HealthDamageService healthService = Object.FindAnyObjectByType<HealthDamageService>();

            GameObject waveDirectorGo = FindOrCreateRoot(scene, "WaveDirector");
            if (!waveDirectorGo.TryGetComponent(out WaveDirector director))
            {
                director = waveDirectorGo.AddComponent<WaveDirector>();
            }

            var wdSerialized = new SerializedObject(director);
            wdSerialized.FindProperty("directorConfig").objectReferenceValue = waveDirCfg;
            wdSerialized.FindProperty("featureFlags").objectReferenceValue = flags;
            wdSerialized.FindProperty("poolService").objectReferenceValue = poolService;
            wdSerialized.FindProperty("simulationCoordinator").objectReferenceValue = coordinator;
            wdSerialized.FindProperty("runStateManager").objectReferenceValue = stateManager;
            wdSerialized.FindProperty("runLifecycleController").objectReferenceValue = lifecycle;
            wdSerialized.FindProperty("arenaBounds").objectReferenceValue = arenaBounds;
            wdSerialized.FindProperty("playerTransform").objectReferenceValue = playerMovement.transform;
            wdSerialized.FindProperty("healthServiceBehaviour").objectReferenceValue = healthService;
            wdSerialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(waveDirectorGo);

            GameObject steeringGo = FindOrCreateRoot(scene, "EnemySteering2D");
            if (!steeringGo.TryGetComponent(out EnemySteering2D steering))
            {
                steering = steeringGo.AddComponent<EnemySteering2D>();
            }

            var stSerialized = new SerializedObject(steering);
            stSerialized.FindProperty("poolService").objectReferenceValue = poolService;
            stSerialized.FindProperty("simulationCoordinator").objectReferenceValue = coordinator;
            stSerialized.FindProperty("runStateManager").objectReferenceValue = stateManager;
            stSerialized.FindProperty("runLifecycleController").objectReferenceValue = lifecycle;
            stSerialized.FindProperty("arenaBounds").objectReferenceValue = arenaBounds;
            stSerialized.FindProperty("playerTransform").objectReferenceValue = playerMovement.transform;
            stSerialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(steeringGo);

            GameObject teleGo = FindOrCreateRoot(scene, "BossTelegraphVisual");
            if (!teleGo.TryGetComponent(out BossTelegraphVisual teleVisual))
            {
                teleVisual = teleGo.AddComponent<BossTelegraphVisual>();
            }

            var tvSerialized = new SerializedObject(teleVisual);
            tvSerialized.FindProperty("dashedRingSprite").objectReferenceValue = telegraphRingSprite;
            tvSerialized.FindProperty("alertMarkerSprite").objectReferenceValue = telegraphAlertSprite;
            tvSerialized.FindProperty("sharedUnlitMaterial").objectReferenceValue = unlitMat;
            tvSerialized.FindProperty("runLifecycleController").objectReferenceValue = lifecycle;
            tvSerialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(teleGo);

            GameObject showcaseGo = FindOrCreateRoot(scene, "WaveEnemyPreviewShowcase");
            if (!showcaseGo.TryGetComponent(out WaveEnemyPreviewShowcase showcase))
            {
                showcase = showcaseGo.AddComponent<WaveEnemyPreviewShowcase>();
            }

            var scSerialized = new SerializedObject(showcase);
            scSerialized.FindProperty("keepSteadyShowcase").boolValue = true;
            scSerialized.FindProperty("batConfig").objectReferenceValue = batCfg;
            scSerialized.FindProperty("skeletonConfig").objectReferenceValue = skeletonCfg;
            scSerialized.FindProperty("pumpkinGhoulConfig").objectReferenceValue = pumpkinCfg;
            scSerialized.FindProperty("eliteConfig").objectReferenceValue = eliteCfg;
            scSerialized.FindProperty("bossConfig").objectReferenceValue = bossCfg;
            scSerialized.FindProperty("bossTelegraphRingSprite").objectReferenceValue = telegraphRingSprite;
            scSerialized.FindProperty("bossTelegraphAlertSprite").objectReferenceValue = telegraphAlertSprite;
            scSerialized.FindProperty("sharedUnlitMaterial").objectReferenceValue = unlitMat;
            scSerialized.ApplyModifiedPropertiesWithoutUndo();
            showcase.EnsureShowcaseCreated();
            EditorUtility.SetDirty(showcaseGo);

            return ValidateSceneLightBudget(scene);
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

        private static void DisableShowcaseFlag<T>(Scene scene) where T : MonoBehaviour
        {
            SetShowcaseFlag<T>(scene, false);
        }

        private static void SetShowcaseFlag<T>(Scene scene, bool enabled) where T : MonoBehaviour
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
                prop.boolValue = enabled;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(comp.gameObject);
            }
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
                Debug.LogError($"[WaveEnemyAssetBuilder] Light2D budget exceeded in '{scene.path}': found {count}, max allowed is 2.");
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
