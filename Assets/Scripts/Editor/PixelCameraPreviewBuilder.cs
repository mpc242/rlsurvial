using System.Collections.Generic;
using System.IO;
using LastSpark.Core.Health;
using LastSpark.Core.Lifecycle;
using LastSpark.Core.State;
using LastSpark.Foundation.Input;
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
    /// Generates crisp <c>16 PPU</c> <c>Point</c>-filtered dark-Halloween preview sprites under
    /// <c>Assets/Art/Preview/</c> and builds <c>Assets/Scenes/SampleScene.unity</c> for Story 2-3
    /// (<c>TR-movement-003</c>, <c>ADR-0003</c>, <c>ADR-0004</c>) via Editor menu or headless batchmode.
    /// </summary>
    /// <example>
    /// <code>
    /// // From command line:
    /// // Unity.exe -batchmode -quit -projectPath . -executeMethod LastSpark.Editor.PixelCameraPreviewBuilder.BuildPreviewScene -logFile -
    /// PixelCameraPreviewBuilder.BuildPreviewScene();
    /// </code>
    /// </example>
    public static class PixelCameraPreviewBuilder
    {
        /// <summary>Directory containing generated preview pixel art sprites.</summary>
        public const string PreviewArtDirectory = "Assets/Art/Preview";

        /// <summary>Asset path of the <c>16x16</c> Lantern Bearer player sprite.</summary>
        public const string LanternBearerSpritePath = PreviewArtDirectory + "/LanternBearer.png";

        /// <summary>Asset path of the <c>16x16</c> tileable graveyard floor sprite.</summary>
        public const string GraveyardFloorTilePath = PreviewArtDirectory + "/GraveyardFloorTile.png";

        /// <summary>Asset path of the <c>16x32</c> graveyard perimeter fence post sprite.</summary>
        public const string FencePostSpritePath = PreviewArtDirectory + "/FencePost.png";

        /// <summary>Asset path of the <c>16x24</c> visual-only interior tombstone sprite.</summary>
        public const string TombstoneDecorSpritePath = PreviewArtDirectory + "/TombstoneDecor.png";

        /// <summary>Asset path of the <c>16x16</c> Halloween bat enemy preview sprite.</summary>
        public const string BatEnemySpritePath = PreviewArtDirectory + "/BatEnemy.png";

        /// <summary>Asset path of the <c>16x16</c> damage popup preview marker sprite (<c>-35</c>).</summary>
        public const string DamagePopupSpritePath = PreviewArtDirectory + "/DamagePopupPreview.png";

        /// <summary>Shared SRP-Batcher hit-flash material path created by <c>HitFlashAssetBuilder</c>.</summary>
        public const string HitFlashMaterialPath = "Assets/Materials/M_SpriteHitFlash.mat";

        /// <summary>Target playable preview scene path.</summary>
        public const string SampleScenePath = "Assets/Scenes/SampleScene.unity";

        private const string SpriteLitMaterialPath =
            "Packages/com.unity.render-pipelines.universal/Runtime/Materials/Sprite-Lit-Default.mat";

        /// <summary>
        /// Generates all dark-Halloween preview sprites at <c>16 PPU</c> with <c>FilterMode.Point</c>,
        /// rebuilds <c>Assets/Scenes/SampleScene.unity</c> with <c>48x32</c> <see cref="ArenaBounds"/>,
        /// tiled ground, collider-free decor, <see cref="PlayerMovement"/>, <see cref="PixelCameraFollow"/>,
        /// <see cref="RunStateManager"/>, <see cref="RunLifecycleController"/>, and URP 2D lighting,
        /// and ensures <c>SampleScene.unity</c> is enabled in <see cref="EditorBuildSettings.scenes"/>.
        /// </summary>
        [MenuItem("LastSpark/Build/Generate Pixel Camera Preview Scene")]
        public static void BuildPreviewScene()
        {
            EnsureFolderExists("Assets/Art");
            EnsureFolderExists(PreviewArtDirectory);
            EnsureFolderExists("Assets/Scenes");

            Sprite lanternBearer = CreateOrUpdateSprite(
                LanternBearerSpritePath,
                16,
                16,
                wrapRepeat: false,
                PaintLanternBearer);

            Sprite floorTile = CreateOrUpdateSprite(
                GraveyardFloorTilePath,
                16,
                16,
                wrapRepeat: true,
                PaintGraveyardFloorTile);

            Sprite fencePost = CreateOrUpdateSprite(
                FencePostSpritePath,
                16,
                32,
                wrapRepeat: false,
                PaintFencePost);

            Sprite tombstone = CreateOrUpdateSprite(
                TombstoneDecorSpritePath,
                16,
                24,
                wrapRepeat: false,
                PaintTombstoneDecor);

            Sprite batEnemy = CreateOrUpdateSprite(
                BatEnemySpritePath,
                16,
                16,
                wrapRepeat: false,
                PaintBatEnemy);

            Sprite damagePopup = CreateOrUpdateSprite(
                DamagePopupSpritePath,
                16,
                16,
                wrapRepeat: false,
                PaintDamagePopupPreview);

            if (lanternBearer == null || floorTile == null || fencePost == null || tombstone == null || batEnemy == null || damagePopup == null)
            {
                Debug.LogError("[PixelCameraPreviewBuilder] Failed to generate or load one or more preview sprites.");
                ExitBatchModeOnFailure();
                return;
            }

            Material spriteLitMaterial = AssetDatabase.LoadAssetAtPath<Material>(SpriteLitMaterialPath);
            Material hitFlashMaterial = AssetDatabase.LoadAssetAtPath<Material>(HitFlashMaterialPath);
            if (hitFlashMaterial == null)
            {
                Debug.LogWarning($"[PixelCameraPreviewBuilder] '{HitFlashMaterialPath}' not found yet; run HitFlashAssetBuilder first for full #FFFFFF preview.");
            }

            PhysicsMaterial2D zeroFrictionMaterial =
                AssetDatabase.LoadAssetAtPath<PhysicsMaterial2D>(ArenaBoundsBuilder.ZeroFrictionMaterialAssetPath);

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            CreateGlobalAmbientLight();
            ArenaBounds arenaBounds = CreateArenaBounds(zeroFrictionMaterial);
            CreateGraveyardFloor(floorTile, spriteLitMaterial);
            CreateEnvironmentDecor(fencePost, tombstone, spriteLitMaterial);

            GameObject player = CreatePlayer(lanternBearer, spriteLitMaterial, zeroFrictionMaterial, out PlayerInputReader inputReader, out PlayerMovement playerMovement);
            CreateHitFlashShowcase(batEnemy, damagePopup, spriteLitMaterial, hitFlashMaterial);
            CreateMainCamera(player.transform, arenaBounds);
            CreateCoreOrchestrators(playerMovement, inputReader);

            bool saved = EditorSceneManager.SaveScene(scene, SampleScenePath);
            if (!saved)
            {
                Debug.LogError($"[PixelCameraPreviewBuilder] Failed to save '{SampleScenePath}'.");
                ExitBatchModeOnFailure();
                return;
            }

            EnsureSampleSceneInBuildSettings();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[PixelCameraPreviewBuilder] Built preview sprites and '{SampleScenePath}' cleanly.");
        }

        private static GameObject CreateGlobalAmbientLight()
        {
            var lightGo = new GameObject("Global Light 2D");
            Light2D globalLight = lightGo.AddComponent<Light2D>();
            globalLight.lightType = Light2D.LightType.Global;
            globalLight.color = new Color(30f / 255f, 32f / 255f, 48f / 255f, 1f); // #1E2030
            globalLight.intensity = 0.35f;
            return lightGo;
        }

        private static ArenaBounds CreateArenaBounds(PhysicsMaterial2D zeroFrictionMaterial)
        {
            GameObject arenaPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ArenaBoundsBuilder.ArenaBoundsPrefabAssetPath);
            GameObject arenaGo;

            if (arenaPrefab != null)
            {
                arenaGo = (GameObject)PrefabUtility.InstantiatePrefab(arenaPrefab);
            }
            else
            {
                arenaGo = new GameObject("ArenaBounds");
            }

            arenaGo.transform.position = Vector3.zero;
            arenaGo.transform.rotation = Quaternion.identity;
            arenaGo.transform.localScale = Vector3.one;

            if (!arenaGo.TryGetComponent(out ArenaBounds bounds))
            {
                bounds = arenaGo.AddComponent<ArenaBounds>();
            }

            bounds.ConfigurePerimeter(zeroFrictionMaterial);
            EditorUtility.SetDirty(arenaGo);
            return bounds;
        }

        private static void CreateGraveyardFloor(Sprite floorTile, Material spriteLitMaterial)
        {
            var floorGo = new GameObject("GraveyardFloor");
            floorGo.transform.position = Vector3.zero;

            SpriteRenderer sr = floorGo.AddComponent<SpriteRenderer>();
            sr.sprite = floorTile;
            sr.drawMode = SpriteDrawMode.Tiled;
            sr.size = new Vector2(
                ArenaBounds.DefaultHalfWidth * 2f,
                ArenaBounds.DefaultHalfHeight * 2f);
            sr.sortingOrder = -100;

            if (spriteLitMaterial != null)
            {
                sr.sharedMaterial = spriteLitMaterial;
            }
        }

        private static void CreateEnvironmentDecor(Sprite fencePost, Sprite tombstone, Material spriteLitMaterial)
        {
            var decorRoot = new GameObject("EnvironmentDecor");

            // Perimeter fence posts along outer edge (visual-only, zero colliders per ADR-0001)
            for (float y = -16f; y <= 16f; y += 4f)
            {
                SpawnDecorSprite(decorRoot.transform, $"Fence_Left_{y:0}", fencePost, new Vector3(-24.25f, y, 0f), -10, spriteLitMaterial);
                SpawnDecorSprite(decorRoot.transform, $"Fence_Right_{y:0}", fencePost, new Vector3(24.25f, y, 0f), -10, spriteLitMaterial);
            }

            for (float x = -20f; x <= 20f; x += 4f)
            {
                SpawnDecorSprite(decorRoot.transform, $"Fence_Top_{x:0}", fencePost, new Vector3(x, 16.25f, 0f), -10, spriteLitMaterial);
                SpawnDecorSprite(decorRoot.transform, $"Fence_Bottom_{x:0}", fencePost, new Vector3(x, -16.25f, 0f), -10, spriteLitMaterial);
            }

            // Interior visual-only tombstones (strictly 0 colliders / 0 rigidbodies per ADR-0001)
            Vector2[] tombstonePositions =
            {
                new Vector2(-8f, 5f),
                new Vector2(9f, 6f),
                new Vector2(-11f, -6f),
                new Vector2(7f, -5f),
                new Vector2(15f, 2f),
                new Vector2(-15f, -2f),
                new Vector2(0f, 10f),
                new Vector2(0f, -10f)
            };

            for (int i = 0; i < tombstonePositions.Length; i++)
            {
                Vector2 pos = tombstonePositions[i];
                SpawnDecorSprite(
                    decorRoot.transform,
                    $"TombstoneDecor_{i + 1:00}",
                    tombstone,
                    new Vector3(pos.x, pos.y, 0f),
                    -5,
                    spriteLitMaterial);
            }
        }

        private static void SpawnDecorSprite(
            Transform parent,
            string objectName,
            Sprite sprite,
            Vector3 worldPos,
            int sortingOrder,
            Material spriteLitMaterial)
        {
            var go = new GameObject(objectName);
            go.transform.SetParent(parent, false);
            go.transform.position = worldPos;

            SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.sortingOrder = sortingOrder;

            if (spriteLitMaterial != null)
            {
                sr.sharedMaterial = spriteLitMaterial;
            }
        }

        private static GameObject CreatePlayer(
            Sprite lanternBearer,
            Material spriteLitMaterial,
            PhysicsMaterial2D zeroFrictionMaterial,
            out PlayerInputReader inputReader,
            out PlayerMovement movement)
        {
            var playerGo = new GameObject("Player");
            playerGo.transform.position = Vector3.zero;

            int playerLayer = LayerMask.NameToLayer(PlayerMovement.PlayerLayerName);
            if (playerLayer >= 0)
            {
                playerGo.layer = playerLayer;
            }

            inputReader = playerGo.AddComponent<PlayerInputReader>();

            SpriteRenderer sr = playerGo.AddComponent<SpriteRenderer>();
            sr.sprite = lanternBearer;
            sr.sortingOrder = 10;
            if (spriteLitMaterial != null)
            {
                sr.sharedMaterial = spriteLitMaterial;
            }

            movement = playerGo.AddComponent<PlayerMovement>();

            var movementSerialized = new SerializedObject(movement);
            movementSerialized.FindProperty("inputReader").objectReferenceValue = inputReader;
            movementSerialized.FindProperty("spriteRenderer").objectReferenceValue = sr;
            if (zeroFrictionMaterial != null)
            {
                movementSerialized.FindProperty("zeroFrictionMaterial").objectReferenceValue = zeroFrictionMaterial;
            }

            movementSerialized.ApplyModifiedPropertiesWithoutUndo();

            movement.Configure(inputReader, sr);
            movement.EnsurePhysicsConfigured();

            // Single dynamic Point Light 2D on Player per ADR-0004 (1 Point + 1 Global budget)
            var lanternGo = new GameObject("LanternLight2D");
            lanternGo.transform.SetParent(playerGo.transform, false);
            lanternGo.transform.localPosition = new Vector3(0.25f, 0.05f, 0f);

            Light2D pointLight = lanternGo.AddComponent<Light2D>();
            pointLight.lightType = Light2D.LightType.Point;
            pointLight.color = new Color(1f, 179f / 255f, 71f / 255f, 1f); // #FFB347
            pointLight.intensity = 1.6f;
            pointLight.pointLightInnerRadius = 1.5f;
            pointLight.pointLightOuterRadius = 6.5f;
            pointLight.falloffIntensity = 0.5f;

            return playerGo;
        }

        private static void CreateHitFlashShowcase(
            Sprite batSprite,
            Sprite damagePopupSprite,
            Material spriteLitMaterial,
            Material hitFlashMaterial)
        {
            var showcaseRoot = new GameObject("HitFlashPreviewShowcase");
            showcaseRoot.transform.position = Vector3.zero;

            var normalBatGo = new GameObject("BatPreview_Normal");
            normalBatGo.transform.SetParent(showcaseRoot.transform, false);
            normalBatGo.transform.position = new Vector3(2.2f, 0.8f, 0f);
            SpriteRenderer normalSr = normalBatGo.AddComponent<SpriteRenderer>();
            normalSr.sprite = batSprite;
            normalSr.sortingOrder = 8;
            if (spriteLitMaterial != null)
            {
                normalSr.sharedMaterial = spriteLitMaterial;
            }

            var flashBatGo = new GameObject("BatPreview_HitFlash");
            flashBatGo.transform.SetParent(showcaseRoot.transform, false);
            flashBatGo.transform.position = new Vector3(-2.2f, 0.8f, 0f);
            SpriteRenderer flashSr = flashBatGo.AddComponent<SpriteRenderer>();
            flashSr.sprite = batSprite;
            flashSr.sortingOrder = 8;
            flashSr.sharedMaterial = hitFlashMaterial != null ? hitFlashMaterial : spriteLitMaterial;

            var popupGo = new GameObject("DamagePopupPreview");
            popupGo.transform.SetParent(showcaseRoot.transform, false);
            popupGo.transform.position = new Vector3(-2.2f, 1.75f, 0f);
            SpriteRenderer popupSr = popupGo.AddComponent<SpriteRenderer>();
            popupSr.sprite = damagePopupSprite;
            popupSr.sortingOrder = 12;
            if (spriteLitMaterial != null)
            {
                popupSr.sharedMaterial = spriteLitMaterial;
            }

            HitFlashPreviewShowcase showcase = showcaseRoot.AddComponent<HitFlashPreviewShowcase>();
            var serialized = new SerializedObject(showcase);
            serialized.FindProperty("normalBatRenderer").objectReferenceValue = normalSr;
            serialized.FindProperty("flashBatRenderer").objectReferenceValue = flashSr;
            serialized.FindProperty("damageMarkerRenderer").objectReferenceValue = popupSr;
            serialized.FindProperty("defaultMaterial").objectReferenceValue = spriteLitMaterial;
            serialized.FindProperty("hitFlashMaterial").objectReferenceValue = hitFlashMaterial;
            serialized.FindProperty("keepSteadyFlash").boolValue = true;
            serialized.FindProperty("flashDuration").floatValue = PooledEnemy.DefaultHitFlashDuration;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            showcase.Configure(normalSr, flashSr, spriteLitMaterial, hitFlashMaterial, popupSr, steadyFlash: true);
        }

        private static GameObject CreateMainCamera(Transform followTarget, ArenaBounds arenaBounds)
        {
            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            camGo.transform.position = new Vector3(0f, 0f, PixelCameraFollow.DefaultCameraZ);

            Camera cam = camGo.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = PixelCameraFollow.DefaultOrthographicSize;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = PixelCameraFollow.DefaultBackgroundColor;
            cam.nearClipPlane = 0.3f;
            cam.farClipPlane = 1000f;

            camGo.AddComponent<UniversalAdditionalCameraData>();
            camGo.AddComponent<AudioListener>();

            PixelCameraFollow follow = camGo.AddComponent<PixelCameraFollow>();
            follow.Configure(followTarget, cam, arenaBounds);

            var followSerialized = new SerializedObject(follow);
            followSerialized.FindProperty("targetCamera").objectReferenceValue = cam;
            followSerialized.FindProperty("followTarget").objectReferenceValue = followTarget;
            followSerialized.FindProperty("arenaBounds").objectReferenceValue = arenaBounds;
            followSerialized.FindProperty("orthographicSize").floatValue = PixelCameraFollow.DefaultOrthographicSize;
            followSerialized.FindProperty("followSmooth").floatValue = PixelCameraFollow.DefaultFollowSmooth;
            followSerialized.FindProperty("arenaHalfWidth").floatValue = PixelCameraFollow.DefaultArenaHalfWidth;
            followSerialized.FindProperty("arenaHalfHeight").floatValue = PixelCameraFollow.DefaultArenaHalfHeight;
            followSerialized.FindProperty("cameraZ").floatValue = PixelCameraFollow.DefaultCameraZ;
            followSerialized.ApplyModifiedPropertiesWithoutUndo();

            return camGo;
        }

        private static void CreateCoreOrchestrators(PlayerMovement playerMovement, PlayerInputReader inputReader)
        {
            var stateManagerGo = new GameObject("RunStateManager");
            RunStateManager stateManager = stateManagerGo.AddComponent<RunStateManager>();
            stateManager.Configure(playerMovement, inputReader);

            var stateSerialized = new SerializedObject(stateManager);
            stateSerialized.FindProperty("playerMovement").objectReferenceValue = playerMovement;
            stateSerialized.FindProperty("inputReader").objectReferenceValue = inputReader;
            stateSerialized.FindProperty("initialPhase").enumValueIndex = (int)RunPhase.Playing;
            stateSerialized.ApplyModifiedPropertiesWithoutUndo();

            var lifecycleGo = new GameObject("RunLifecycleController");
            lifecycleGo.AddComponent<RunLifecycleController>();
        }

        private static Sprite CreateOrUpdateSprite(
            string assetPath,
            int width,
            int height,
            bool wrapRepeat,
            System.Action<Color32[], int, int> painter)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false)
            {
                filterMode = FilterMode.Point,
                wrapMode = wrapRepeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp
            };

            try
            {
                var pixels = new Color32[width * height];
                painter(pixels, width, height);
                texture.SetPixels32(pixels);
                texture.Apply(updateMipmaps: false, makeNoLongerReadable: false);

                byte[] pngBytes = texture.EncodeToPNG();
                string fullPath = Path.GetFullPath(assetPath);
                string directory = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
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
                importer.wrapMode = wrapRepeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;

                var settings = new TextureImporterSettings();
                importer.ReadTextureSettings(settings);
                settings.spriteMeshType = SpriteMeshType.FullRect;
                settings.spriteAlignment = (int)SpriteAlignment.Center;
                importer.SetTextureSettings(settings);

                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
        }

        private static void PaintLanternBearer(Color32[] pixels, int width, int height)
        {
            Color32 clear = new Color32(0, 0, 0, 0);
            Color32 outline = new Color32(18, 15, 28, 255);
            Color32 cloakDark = new Color32(48, 40, 74, 255);
            Color32 cloakMid = new Color32(72, 62, 108, 255);
            Color32 cloakLight = new Color32(106, 94, 150, 255);
            Color32 faceShadow = new Color32(20, 16, 30, 255);
            Color32 eyeGold = new Color32(255, 224, 130, 255);
            Color32 lanternMetal = new Color32(74, 68, 92, 255);
            Color32 lanternGlow = new Color32(255, 179, 71, 255);
            Color32 lanternCore = new Color32(255, 244, 184, 255);

            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = clear;
            }

            // Boots & cloak skirt
            FillRect(pixels, width, 4, 1, 3, 2, outline);
            FillRect(pixels, width, 9, 1, 3, 2, outline);
            FillRect(pixels, width, 4, 3, 8, 5, cloakDark);
            FillRect(pixels, width, 5, 3, 6, 5, cloakMid);
            FillRect(pixels, width, 6, 4, 3, 4, cloakLight);
            DrawOutlineBorder(pixels, width, 3, 3, 10, 5, outline);

            // Hood & face (facing right)
            FillRect(pixels, width, 4, 8, 8, 6, cloakMid);
            FillRect(pixels, width, 5, 12, 6, 2, cloakLight);
            FillRect(pixels, width, 6, 9, 5, 3, faceShadow);
            SetPixel(pixels, width, height, 8, 10, eyeGold);
            SetPixel(pixels, width, height, 10, 10, eyeGold);
            SetPixel(pixels, width, height, 7, 14, cloakLight);
            SetPixel(pixels, width, height, 8, 14, cloakMid);

            // Extended right arm + glowing amber lantern
            FillRect(pixels, width, 11, 6, 2, 2, cloakLight);
            FillRect(pixels, width, 12, 5, 3, 4, lanternMetal);
            FillRect(pixels, width, 12, 6, 3, 2, lanternGlow);
            SetPixel(pixels, width, height, 13, 7, lanternCore);
            SetPixel(pixels, width, height, 13, 6, lanternCore);
        }

        private static void PaintGraveyardFloorTile(Color32[] pixels, int width, int height)
        {
            Color32 stoneBase = new Color32(34, 32, 48, 255);
            Color32 stoneAlt = new Color32(42, 40, 58, 255);
            Color32 mortar = new Color32(24, 22, 34, 255);
            Color32 moss = new Color32(40, 58, 50, 255);

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    bool isSeam = x == 0 || y == 0 || (y == 8) || (x == 8 && y >= 8) || (x == 4 && y < 8);
                    Color32 color;
                    if (isSeam)
                    {
                        color = mortar;
                    }
                    else if (((x + y) & 1) == 0 && ((x / 4 + y / 4) & 1) == 0)
                    {
                        color = stoneAlt;
                    }
                    else
                    {
                        color = stoneBase;
                    }

                    if ((x == 2 && y == 2) || (x == 3 && y == 2) || (x == 11 && y == 11) || (x == 12 && y == 12))
                    {
                        color = moss;
                    }

                    SetPixel(pixels, width, height, x, y, color);
                }
            }
        }

        private static void PaintFencePost(Color32[] pixels, int width, int height)
        {
            Color32 clear = new Color32(0, 0, 0, 0);
            Color32 ironDark = new Color32(34, 30, 48, 255);
            Color32 ironMid = new Color32(58, 54, 80, 255);
            Color32 ironHighlight = new Color32(92, 86, 122, 255);
            Color32 finialGold = new Color32(140, 118, 78, 255);

            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = clear;
            }

            // Horizontal fence rails
            FillRect(pixels, width, 0, 8, 16, 2, ironDark);
            FillRect(pixels, width, 0, 19, 16, 2, ironDark);
            FillRect(pixels, width, 0, 9, 16, 1, ironMid);
            FillRect(pixels, width, 0, 20, 16, 1, ironMid);

            // Central pillar post
            FillRect(pixels, width, 5, 2, 6, 23, ironDark);
            FillRect(pixels, width, 6, 2, 4, 23, ironMid);
            FillRect(pixels, width, 7, 3, 2, 21, ironHighlight);

            // Pointed finial cap
            FillRect(pixels, width, 4, 24, 8, 2, ironHighlight);
            FillRect(pixels, width, 6, 26, 4, 3, ironMid);
            FillRect(pixels, width, 7, 29, 2, 2, finialGold);
        }

        private static void PaintTombstoneDecor(Color32[] pixels, int width, int height)
        {
            Color32 clear = new Color32(0, 0, 0, 0);
            Color32 outline = new Color32(28, 28, 40, 255);
            Color32 slateDark = new Color32(56, 60, 78, 255);
            Color32 slateLight = new Color32(84, 90, 114, 255);
            Color32 moss = new Color32(46, 70, 56, 255);

            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = clear;
            }

            // Base plinth + rounded slab
            FillRect(pixels, width, 2, 1, 12, 3, outline);
            FillRect(pixels, width, 3, 2, 10, 2, slateDark);
            FillRect(pixels, width, 3, 4, 10, 14, slateDark);
            FillRect(pixels, width, 4, 4, 8, 14, slateLight);
            FillRect(pixels, width, 4, 18, 8, 2, slateLight);
            FillRect(pixels, width, 5, 20, 6, 1, slateLight);

            // Engraved cross + crack + moss accent
            FillRect(pixels, width, 7, 9, 2, 7, outline);
            FillRect(pixels, width, 5, 13, 6, 2, outline);
            FillRect(pixels, width, 3, 2, 4, 2, moss);
            SetPixel(pixels, width, height, 10, 6, moss);
            SetPixel(pixels, width, height, 11, 5, moss);
        }

        private static void PaintBatEnemy(Color32[] pixels, int width, int height)
        {
            Color32 clear = new Color32(0, 0, 0, 0);
            Color32 outline = new Color32(28, 22, 44, 255);
            Color32 wingDark = new Color32(62, 50, 92, 255);
            Color32 wingMid = new Color32(92, 74, 136, 255);
            Color32 wingEdge = new Color32(133, 110, 181, 255);
            Color32 bodySlate = new Color32(51, 45, 74, 255);
            Color32 eyeCrimson = new Color32(230, 57, 70, 255); // #E63946
            Color32 fangWhite = new Color32(238, 232, 246, 255);

            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = clear;
            }

            // Outspread bat wings (left & right symmetric)
            FillRect(pixels, width, 1, 7, 5, 4, wingDark);
            FillRect(pixels, width, 2, 8, 4, 3, wingMid);
            FillRect(pixels, width, 1, 10, 4, 1, wingEdge);
            SetPixel(pixels, width, height, 1, 6, outline);
            SetPixel(pixels, width, height, 3, 6, outline);
            SetPixel(pixels, width, height, 5, 6, outline);

            FillRect(pixels, width, 10, 7, 5, 4, wingDark);
            FillRect(pixels, width, 10, 8, 4, 3, wingMid);
            FillRect(pixels, width, 11, 10, 4, 1, wingEdge);
            SetPixel(pixels, width, height, 14, 6, outline);
            SetPixel(pixels, width, height, 12, 6, outline);
            SetPixel(pixels, width, height, 10, 6, outline);

            // Central bat torso & head with pointed ears
            FillRect(pixels, width, 5, 5, 6, 6, outline);
            FillRect(pixels, width, 6, 5, 4, 6, bodySlate);
            FillRect(pixels, width, 6, 11, 1, 2, wingEdge);
            FillRect(pixels, width, 9, 11, 1, 2, wingEdge);
            SetPixel(pixels, width, height, 6, 13, outline);
            SetPixel(pixels, width, height, 9, 13, outline);

            // Glowing crimson eyes & tiny fangs
            SetPixel(pixels, width, height, 6, 8, eyeCrimson);
            SetPixel(pixels, width, height, 9, 8, eyeCrimson);
            SetPixel(pixels, width, height, 7, 6, fangWhite);
            SetPixel(pixels, width, height, 8, 6, fangWhite);

            // Feet
            SetPixel(pixels, width, height, 6, 4, outline);
            SetPixel(pixels, width, height, 9, 4, outline);
        }

        private static void PaintDamagePopupPreview(Color32[] pixels, int width, int height)
        {
            Color32 clear = new Color32(0, 0, 0, 0);
            Color32 shadow = new Color32(18, 15, 28, 255);
            Color32 textWhite = new Color32(255, 255, 255, 255);
            Color32 accentGold = new Color32(255, 179, 71, 255);

            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = clear;
            }

            // Crisp 3x5 pixel glyphs for "-35" centered in 16x16 with 1px dark outline
            // '-' at x=2..4, y=7
            PlotGlyph(pixels, width, height, 2, 7, new[] { "   ", "   ", "###", "   ", "   " }, textWhite, shadow);
            // '3' at x=6..8, y=5..9
            PlotGlyph(pixels, width, height, 6, 5, new[] { "###", "  #", "###", "  #", "###" }, textWhite, shadow);
            // '5' at x=10..12, y=5..9
            PlotGlyph(pixels, width, height, 10, 5, new[] { "###", "#  ", "###", "  #", "###" }, accentGold, shadow);
        }

        private static void PlotGlyph(
            Color32[] pixels,
            int texWidth,
            int texHeight,
            int originX,
            int originY,
            string[] rowsTopDown,
            Color32 fg,
            Color32 outline)
        {
            int rowCount = rowsTopDown.Length;
            for (int r = 0; r < rowCount; r++)
            {
                string row = rowsTopDown[r];
                int py = originY + (rowCount - 1 - r);
                for (int c = 0; c < row.Length; c++)
                {
                    if (row[c] != '#')
                    {
                        continue;
                    }

                    int px = originX + c;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0)
                            {
                                continue;
                            }

                            int nx = px + dx;
                            int ny = py + dy;
                            if (nx >= 0 && nx < texWidth && ny >= 0 && ny < texHeight &&
                                pixels[(ny * texWidth) + nx].a == 0)
                            {
                                SetPixel(pixels, texWidth, texHeight, nx, ny, outline);
                            }
                        }
                    }
                }
            }

            for (int r = 0; r < rowCount; r++)
            {
                string row = rowsTopDown[r];
                int py = originY + (rowCount - 1 - r);
                for (int c = 0; c < row.Length; c++)
                {
                    if (row[c] == '#')
                    {
                        SetPixel(pixels, texWidth, texHeight, originX + c, py, fg);
                    }
                }
            }
        }

        private static void FillRect(Color32[] pixels, int texWidth, int x, int y, int rectWidth, int rectHeight, Color32 color)
        {
            int texHeight = pixels.Length / texWidth;
            for (int py = y; py < y + rectHeight; py++)
            {
                for (int px = x; px < x + rectWidth; px++)
                {
                    SetPixel(pixels, texWidth, texHeight, px, py, color);
                }
            }
        }

        private static void DrawOutlineBorder(Color32[] pixels, int texWidth, int x, int y, int rectWidth, int rectHeight, Color32 color)
        {
            int texHeight = pixels.Length / texWidth;
            for (int py = y; py < y + rectHeight; py++)
            {
                SetPixel(pixels, texWidth, texHeight, x, py, color);
                SetPixel(pixels, texWidth, texHeight, x + rectWidth - 1, py, color);
            }
        }

        private static void SetPixel(Color32[] pixels, int texWidth, int texHeight, int x, int y, Color32 color)
        {
            if (x < 0 || x >= texWidth || y < 0 || y >= texHeight)
            {
                return;
            }

            pixels[(y * texWidth) + x] = color;
        }

        private static void EnsureSampleSceneInBuildSettings()
        {
            EditorBuildSettingsScene[] existing = EditorBuildSettings.scenes;
            var updated = new List<EditorBuildSettingsScene>(existing.Length + 1);
            bool found = false;

            for (int i = 0; i < existing.Length; i++)
            {
                EditorBuildSettingsScene entry = existing[i];
                if (string.Equals(entry.path, SampleScenePath, System.StringComparison.OrdinalIgnoreCase))
                {
                    entry.enabled = true;
                    found = true;
                }

                updated.Add(entry);
            }

            if (!found)
            {
                updated.Insert(0, new EditorBuildSettingsScene(SampleScenePath, true));
            }

            EditorBuildSettings.scenes = updated.ToArray();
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
